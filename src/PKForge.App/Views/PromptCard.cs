using PKForge.App.Theme;
using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>How a prompt asks: a line of text, one slot per letter, a number with arrows, or lines.</summary>
internal enum PromptKind { Field, Slots, Number, Lines }

/// <summary>What a prompt shows: its title, what is typed and where the caret is, and its keys.</summary>
internal sealed record PromptScene(string Title, string? Hint, PromptKind Kind, string Text, int Cursor, int Selection,
    bool Caret, int? MaxLength, SKImage? Art, string? Unit, string? EmptyLabel, IReadOnlyList<(string Key, string Label)> Keys)
{
    /// <summary>Why what is written could not be used.</summary>
    public string? Refused { get; init; }
}

/// <summary>Where a prompt's parts are, in the canvas's pixels.</summary>
internal sealed record PromptHits(SKRect Card, SKRect Well, SKRect Up, SKRect Down, IReadOnlyList<SKRect> Slots,
    IReadOnlyList<(string Key, SKRect Rect)> Keys)
{
    /// <summary>Which letter of a line stands at a place across the canvas; null when the card's own measure is used.</summary>
    public Func<float, int>? LetterAt { get; init; }
}

/// <summary>
/// The prompts of the app, in the menus' language: the pop-up's card with its title on a plate over
/// the edge, and what is typed painted by the card itself (the phone's keyboard types into a field
/// nobody sees). A name of a few letters gets a slot per letter, like the games' naming screen; a
/// number in a range sits between ▲ and ▼, like the shops' quantity box; anything else a dark well.
/// </summary>
internal static class PromptCard
{
    private const float Margin = 44, Pad = 40, Head = 70, Foot = 92, TitleSize = 44, TextSize = 46, HintSize = 30;
    private const float ArtSide = 160, WellHeight = 88, SlotWidth = 66, SlotGap = 12, NumberSize = 96;
    internal const float LinesSize = 32;

    private static ColorTheme T => ColorTheme.Current;

    /// <summary>The card and its well in design units, for a canvas this tall (in design units).</summary>
    internal static (SKRect Card, SKRect Well) Layout(PromptScene s, float height)
    {
        if (CounterCard.Counts(s)) return CounterCard.Layout(s, height);
        var art = s.Art is not null && s.Kind is PromptKind.Field or PromptKind.Slots;
        var hint = HintLines(s);
        float width, content;
        switch (s.Kind)
        {
            case PromptKind.Slots:
                var slots = s.MaxLength ?? 8;
                width = MathF.Max(760, slots * (SlotWidth + SlotGap) - SlotGap + 2 * Pad + (art ? ArtSide + Pad : 0) + 40);
                content = MathF.Max(art ? ArtSide : 0, 150 + hint.Count * 40);
                break;
            case PromptKind.Number:
                width = 800;
                content = 60 + 150 + 60 + 50;
                break;
            case PromptKind.Lines:
                width = MathF.Min(1200, UiScale.DesignWidth - 2 * Margin);
                content = hint.Count * 40 + (hint.Count > 0 ? 16 : 0) + MathF.Max(200, MathF.Min(420, height - 2 * Margin - Head - Foot - hint.Count * 40 - 60));
                break;
            default:
                width = MathF.Min(art ? 1080 : 900, UiScale.DesignWidth - 2 * Margin);
                content = MathF.Max(art ? ArtSide : 0, WellHeight + hint.Count * 40 + (hint.Count > 0 ? 18 : 0));
                break;
        }
        // Wide enough for its keys too.
        width = MathF.Max(width, LegendWidth(s.Keys) + 2 * Pad + 40);
        var cardHeight = Head + content + 30 + Foot;
        var card = SKRect.Create((UiScale.DesignWidth - width) / 2, MathF.Max(Margin, (height - cardHeight) / 2), width, cardHeight);
        var left = card.Left + Pad + (art ? ArtSide + Pad : 0);
        var top = card.Top + Head;
        var well = s.Kind switch
        {
            PromptKind.Number => new SKRect(card.MidX - 170, top + 60, card.MidX + 170, top + 210),
            PromptKind.Lines => new SKRect(card.Left + Pad, top + hint.Count * 40 + (hint.Count > 0 ? 16 : 0), card.Right - Pad, top + content),
            PromptKind.Slots => new SKRect(left, top + 20, card.Right - Pad, top + 140),
            _ => new SKRect(left, top + (art ? 20 : 0), card.Right - Pad, top + (art ? 20 : 0) + WellHeight),
        };
        return (card, well);
    }

    /// <summary>The hint, wrapped; a hint that only repeats the title is left out.</summary>
    private static List<string> HintLines(PromptScene s)
    {
        if (s.Refused is { } no) return [.. SummaryInk.Wrap(no, HintSize, 1100).Take(2)];
        if (s.Kind == PromptKind.Number || string.IsNullOrWhiteSpace(s.Hint)
            || string.Equals(s.Hint.Trim(), s.Title.Trim(), StringComparison.OrdinalIgnoreCase)) return [];
        var width = s.Kind == PromptKind.Lines ? 1100 : 720;
        return [.. s.Hint.Split('\n').SelectMany(p => SummaryInk.Wrap(p, HintSize, width)).Take(4)];
    }

    public static PromptHits Paint(SKCanvas c, SKImageInfo info, PromptScene s)
    {
        if (CounterCard.Counts(s)) return CounterCard.Paint(c, info, s);
        var unit = info.Width / UiScale.DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);

        var (card, well) = Layout(s, height);
        MenuPaint.CardFill(c, card, MenuPaint.FootBand);
        MenuPaint.CardRim(c, card);
        var title = SummaryInk.Fit(s.Title, TitleSize, card.Width - 140);
        var plate = new SKRect(card.Left - 22, card.Top - 32, card.Left - 22 + SummaryInk.Width(title, TitleSize) + 90, card.Top + 34);
        MenuPaint.NamePlate(c, plate);
        MenuPaint.Shadowed(c, title, plate.Left + 34, SummaryInk.Center(plate.MidY, TitleSize), TitleSize, Pksm.Ink);

        if (s.Art is { } art && s.Kind is PromptKind.Field or PromptKind.Slots)
            Framed(c, art, SKRect.Create(card.Left + Pad, card.Top + Head, ArtSide, ArtSide));

        var hint = HintLines(s);
        SKRect up = SKRect.Empty, down = SKRect.Empty;
        var slots = new List<SKRect>();
        switch (s.Kind)
        {
            case PromptKind.Slots:
                slots = Slots(c, s, well);
                HintBelow(c, hint, well.Left, well.Bottom + 10);
                break;
            case PromptKind.Number:
                (up, down) = Number(c, s, well);
                MenuPaint.Shadowed(c, s.Hint ?? "", well.MidX, SummaryInk.Center(well.Bottom + 86, HintSize), HintSize, Pksm.InkSoft, SKTextAlign.Center);
                break;
            case PromptKind.Lines:
                HintBelow(c, hint, well.Left, card.Top + Head - 10, s.Refused is null ? null : Pksm.Illegal);
                Well(c, well);
                break;
            default:
                Field(c, s, well);
                HintBelow(c, hint, well.Left, well.Bottom + 8);
                break;
        }

        var keys = Legend(c, s.Keys, card.MidX, card.Bottom - MenuPaint.FootBand / 2);

        c.Restore();
        SKRect Up(SKRect r) => r.IsEmpty ? r : new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        return new PromptHits(Up(SKRect.Union(card, plate)), Up(well), Up(up), Up(down), [.. slots.Select(Up)],
            [.. keys.Select(k => (k.Item1, Up(k.Item2)))]);
    }

    private static void HintBelow(SKCanvas c, List<string> lines, float left, float top, SKColor? ink = null)
    {
        var y = top + 22;
        foreach (var line in lines)
        {
            MenuPaint.Shadowed(c, line, left + 4, SummaryInk.Center(y, HintSize), HintSize, ink ?? Pksm.InkSoft);
            y += 40;
        }
    }

    /// <summary>What is named, in a white frame with a dark edge, like a photo.</summary>
    private static void Framed(SKCanvas c, SKImage art, SKRect r)
    {
        using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(SKRect.Inflate(r, 4, 4), edge);
        using (var white = new SKPaint { Color = SKColors.White }) c.DrawRectPx(r, white);
        var inner = SKRect.Inflate(r, -8, -8);
        using (var back = new SKPaint { Color = T.Well }) c.DrawRectPx(inner, back);
        var scale = MathF.Min(inner.Width / art.Width, inner.Height / art.Height);
        if (scale >= 1) scale = MathF.Floor(scale);
        var (w, h) = (art.Width * scale, art.Height * scale);
        c.DrawImage(art, SKRect.Create(inner.MidX - w / 2, inner.MidY - h / 2, w, h),
            new SKSamplingOptions(scale >= 1 ? SKFilterMode.Nearest : SKFilterMode.Linear, SKMipmapMode.None));
    }

    private static void Well(SKCanvas c, SKRect r)
    {
        using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(SKRect.Inflate(r, 3, 3), edge);
        using (var well = new SKPaint { Color = T.Well }) c.DrawRectPx(r, well);
        using (var shade = new SKPaint { Color = PksmPaint.Mix(T.Well, SKColors.Black, 0.35f) }) c.DrawRectPx(new SKRect(r.Left, r.Top, r.Right, r.Top + 4), shade);
    }

    // Light themes keep their active plates white: the selection takes a shade of the cursor's ink there.
    private static SKColor Highlight => T.Light ? PksmPaint.Mix(T.Well, MenuPaint.CursorInk, 0.22f) : T.TabActiveBottom;

    /// <summary>A line of text in the well: the selection lit, the caret a white bar; a long line follows its caret.</summary>
    private static void Field(SKCanvas c, PromptScene s, SKRect r)
    {
        Well(c, r);
        var inner = new SKRect(r.Left + 26, r.Top, r.Right - 26, r.Bottom);
        var text = s.Text;
        var baseline = SummaryInk.Center(r.MidY, TextSize);
        if (text.Length == 0 && s.EmptyLabel is { Length: > 0 } empty)
            MenuPaint.Shadowed(c, empty, inner.Left, baseline, TextSize, Pksm.InkSoft);
        var caretX = SummaryInk.Width(text[..Math.Clamp(s.Cursor, 0, text.Length)], TextSize);
        var shift = MathF.Max(0, caretX - (inner.Width - 12));
        c.Save();
        c.ClipRect(inner);
        if (s.Selection > 0)
        {
            var from = Math.Clamp(s.Cursor, 0, text.Length);
            var to = Math.Clamp(s.Cursor + s.Selection, 0, text.Length);
            var x0 = inner.Left - shift + SummaryInk.Width(text[..from], TextSize);
            var x1 = inner.Left - shift + SummaryInk.Width(text[..to], TextSize);
            using var lit = new SKPaint { Color = Highlight };
            c.DrawRectPx(new SKRect(x0 - 4, r.Top + 16, x1 + 4, r.Bottom - 16), lit);
        }
        if (text.Length > 0) MenuPaint.Shadowed(c, text, inner.Left - shift, baseline, TextSize, Pksm.Ink);
        if (s.Caret && s.Selection == 0)
        {
            using var bar = new SKPaint { Color = MenuPaint.CursorInk };
            // In the gap after the last letter before it: the pixel face leaves one pixel between letters.
            var x = inner.Left - shift + caretX - (caretX > 0 ? TextSize / 12f : 0);
            c.DrawRectPx(new SKRect(x - 2, r.Top + 14, x + 3, r.Bottom - 14), bar);
        }
        c.Restore();
        if (s.MaxLength is { } max)
            MenuPaint.Shadowed(c, $"{text.Length} / {max}", r.Right, SummaryInk.Center(r.Bottom + 30, HintSize), HintSize, Pksm.InkSoft, SKTextAlign.Right);
    }

    /// <summary>One slot per letter on an underline, the next one lit with a ▲ under it, as on the games' naming screen.</summary>
    private static List<SKRect> Slots(SKCanvas c, PromptScene s, SKRect r)
    {
        var count = s.MaxLength ?? 8;
        var width = count * (SlotWidth + SlotGap) - SlotGap;
        var left = r.Left + MathF.Max(0, (r.Width - width) / 2);
        var line = r.Top + 96;
        var caret = Math.Clamp(s.Cursor, 0, count - 1);
        var from = Math.Clamp(s.Cursor, 0, s.Text.Length);
        var to = Math.Clamp(s.Cursor + s.Selection, 0, s.Text.Length);
        var rects = new List<SKRect>();
        for (var i = 0; i < count; i++)
        {
            var x = left + i * (SlotWidth + SlotGap);
            var slot = new SKRect(x, r.Top, x + SlotWidth, line + 10);
            rects.Add(slot);
            var selected = s.Selection > 0 && i >= from && i < to;
            if (selected)
                using (var lit = new SKPaint { Color = Highlight }) c.DrawRectPx(new SKRect(x - 2, r.Top + 12, x + SlotWidth + 2, line - 6), lit);
            var here = s.Selection == 0 && i == caret;
            using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(new SKRect(x, line, x + SlotWidth, line + 9), edge);
            using (var under = new SKPaint { Color = here ? MenuPaint.CursorInk : Pksm.InkSoft }) c.DrawRectPx(new SKRect(x + 3, line + 2, x + SlotWidth - 3, line + 7), under);
            if (i < s.Text.Length)
                MenuPaint.Shadowed(c, s.Text[i].ToString(), x + SlotWidth / 2, line - 16, 62, Pksm.Ink, SKTextAlign.Center);
            if (here && s.Caret) Arrow(c, x + SlotWidth / 2, line + 34, up: true, 12);
        }
        return rects;
    }

    /// <summary>The number between ▲ and ▼, like the shops' quantity box.</summary>
    private static (SKRect Up, SKRect Down) Number(SKCanvas c, PromptScene s, SKRect r)
    {
        Well(c, r);
        var baseline = SummaryInk.Center(r.MidY, NumberSize);
        var empty = s.Text.Length == 0;
        var shown = empty ? s.EmptyLabel ?? "" : s.Text;
        var size = empty ? 60 : NumberSize;
        var right = r.Right - 34;
        if (s.Selection > 0 && !empty)
        {
            var w = SummaryInk.Width(shown, size);
            using var lit = new SKPaint { Color = Highlight };
            c.DrawRectPx(new SKRect(right - w - 8, r.Top + 18, right + 6, r.Bottom - 18), lit);
        }
        MenuPaint.Shadowed(c, shown, right, empty ? SummaryInk.Center(r.MidY, size) : baseline, size, empty ? Pksm.InkSoft : Pksm.Ink, SKTextAlign.Right);
        if (s.Unit is { Length: > 0 } unitText)
            MenuPaint.Shadowed(c, unitText, r.Left + 30, SummaryInk.Center(r.MidY + 8, 40), 40, Pksm.InkSoft);
        if (s.Caret && s.Selection == 0 && !empty)
        {
            using var bar = new SKPaint { Color = MenuPaint.CursorInk };
            c.DrawRectPx(new SKRect(right + 4, r.Top + 24, right + 10, r.Bottom - 24), bar);
        }
        var mid = r.MidX + 40;
        Arrow(c, mid, r.Top - 32, up: true, 22);
        Arrow(c, mid, r.Bottom + 32, up: false, 22);
        return (new SKRect(r.Left, r.Top - 70, r.Right, r.Top), new SKRect(r.Left, r.Bottom, r.Right, r.Bottom + 70));
    }

    internal static void Arrow(SKCanvas c, float cx, float cy, bool up, float s)
    {
        using var path = new SKPath();
        if (up) { path.MoveTo(cx - s, cy + s * 0.6f); path.LineTo(cx + s, cy + s * 0.6f); path.LineTo(cx, cy - s * 0.6f); }
        else { path.MoveTo(cx - s, cy - s * 0.6f); path.LineTo(cx + s, cy - s * 0.6f); path.LineTo(cx, cy + s * 0.6f); }
        path.Close();
        using (var fill = new SKPaint { Color = SKColors.White, IsAntialias = !PixelArt.On }) c.DrawPath(path, fill);
        using var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = !PixelArt.On, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
        c.DrawPath(path, edge);
    }

    private const float LegendKey = 48, LegendSize = 34, LegendGap = 12, LegendBetween = 42;

    internal static float LegendWidth(IReadOnlyList<(string Key, string Label)> keys) =>
        keys.Sum(k => LegendKey + LegendGap + SummaryInk.Width(k.Label, LegendSize)) + LegendBetween * Math.Max(0, keys.Count - 1);

    /// <summary>The keys centred at the foot; "+-" is the d-pad, drawn here as the console's cross.</summary>
    internal static List<(string, SKRect)> Legend(SKCanvas c, IReadOnlyList<(string Key, string Label)> keys, float centerX, float mid)
    {
        const float key = LegendKey, size = LegendSize, gap = LegendGap, between = LegendBetween;
        var total = LegendWidth(keys);
        var x = centerX - total / 2;
        var hits = new List<(string, SKRect)>();
        foreach (var (glyph, label) in keys)
        {
            var dest = SKRect.Create(x, mid - key / 2, key, key);
            if (glyph == Dpad) Cross(c, dest);
            else Kit.PaintKey(c, glyph, dest);
            MenuPaint.Shadowed(c, label, x + key + gap, SummaryInk.Center(mid, size), size, Pksm.Ink);
            var width = key + gap + SummaryInk.Width(label, size);
            hits.Add((glyph, new SKRect(x - 16, mid - 36, x + width + 16, mid + 36)));
            x += width + between;
        }
        return hits;
    }

    /// <summary>The legend's name for the d-pad.</summary>
    internal const string Dpad = "+-";

    /// <summary>The d-pad as a key: a pixel cross in the keys' cyan, its centre a shade darker.</summary>
    private static void Cross(SKCanvas c, SKRect r)
    {
        var px = r.Width / 22f;
        var cyan = UiTokens.BagCyanEdge.ToSKColor();
        using var fill = new SKPaint { Color = cyan };
        c.DrawRectPx(new SKRect(r.Left + 7 * px, r.Top + 1 * px, r.Left + 15 * px, r.Top + 21 * px), fill);
        c.DrawRectPx(new SKRect(r.Left + 1 * px, r.Top + 7 * px, r.Left + 21 * px, r.Top + 15 * px), fill);
        using var hub = new SKPaint { Color = PksmPaint.Mix(cyan, SKColors.Black, 0.3f) };
        c.DrawRectPx(new SKRect(r.Left + 9 * px, r.Top + 9 * px, r.Left + 13 * px, r.Top + 13 * px), hub);
    }
}
