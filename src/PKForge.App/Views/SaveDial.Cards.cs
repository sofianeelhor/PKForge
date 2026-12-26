using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The app's two shared windows as the save page shows them: a question or a menu is the right
/// panel, the page staying in sight beside it; a long list stands on the page itself, what the
/// cursor is on told in the panel.
/// </summary>
internal sealed partial class SaveDial
{
    /// <summary>Marks the grid whose windows are drawn as this page's own.</summary>
    public const string HostId = "save-dial";

    public static bool Over(Grid host) => host.StyleId == HostId;

    private static SKRect ToDevice(ChipPage page, SKRect r) =>
        new(r.Left * page.Unit, (r.Top + page.Spare) * page.Unit, r.Right * page.Unit, (r.Bottom + page.Spare) * page.Unit);

    private static void PanelShape(ChipArt a, Dial at, float inset)
    {
        var t = DialTone.Current;
        var edge = new List<DialPoint>();
        for (var y = at.Foot + 20; y > at.Top - 20; y -= 8) edge.Add(new(at.X(y, inset), y));
        edge.Add(new(at.X(at.Top - 20, inset), at.Top - 20));
        edge.Add(new(at.Width + 20, at.Top - 20));
        edge.Add(new(at.Width + 20, at.Foot + 20));
        using var panel = DialArt.Path(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(edge));
        a.Plate(panel, new(t.Panel, t.Panel, t.Edge, 1.2f));
    }

    /// <summary>A title on its iced plate, against the panel's edge; as large as it fits.</summary>
    private static void PanelTitle(ChipArt a, Dial at, float inset, string title)
    {
        var size = 24f;
        var room = at.Width - at.X(22, inset) - 34;
        while (size > 12 && ChipArt.Measure(title, size) > room) size -= 4;
        title = ChipArt.Fit(title, room, size);
        var end = at.X(34, inset + 10) + ChipArt.Measure(title, size) + 6;
        a.Plate([new(at.X(6, inset + 4), 8, 4), new(end, 8, 4), new(end + 9, 36, 4), new(at.X(36, inset + 4), 36, 4)], DialPlate.Gloss, shadow: true);
        a.Text(title, at.X(34, inset + 10), 22, DialTone.Current.Ink, size, shade: Under);
    }

    // ── A name, a number, lines ────────────────────────────────────────────

    private const float SlotPitch = 16, ArtTall = 56;

    /// <summary>How far left the panel opens: lines need the most room, a name of a few letters its slots.</summary>
    private static float PromptInset(PromptScene s) => s.Kind switch
    {
        PromptKind.Lines => -200,
        PromptKind.Field => -90,
        PromptKind.Slots => -MathF.Max(0, ((s.MaxLength ?? 8) * SlotPitch) - 165),
        _ => 0,
    };

    /// <summary>Where what's typed goes, in this page's units, and the words over it.</summary>
    private static (SKRect Well, List<string> Hint) PromptAt(Dial at, PromptScene s)
    {
        var left = at.X(Dial.CY, PromptInset(s) + 20);
        var said = s.Kind != PromptKind.Number && !string.Equals(s.Hint?.Trim(), s.Title.Trim(), StringComparison.OrdinalIgnoreCase) ? s.Hint : null;
        List<string> hint = string.IsNullOrWhiteSpace(said) ? [] : [.. said.Split('\n').SelectMany(l => Wrap(l, at.Width - 12 - left)).Take(5)];
        var top = AskTop + (hint.Count == 0 ? 2 : hint.Count * AskLine + 6) + (s.Art is null ? 0 : ArtTall);
        return (s.Kind switch
        {
            PromptKind.Lines => new(left, top, at.Width - 12, at.Foot - 8),
            PromptKind.Number => new(left + 20, top + 40, at.Width - 32, top + 90),
            PromptKind.Slots => new(left, top + 4, at.Width - 12, top + 40),
            _ => new(left, top, at.Width - 12, top + 30),
        }, hint);
    }

    /// <summary>The same place in the canvas's pixels, for the field that is really typed in.</summary>
    public static SKRect PromptWell(SKImageInfo info, PromptScene scene)
    {
        var page = new ChipPage(info);
        return ToDevice(page, PromptAt(new Dial(page), scene).Well);
    }

    public static PromptHits PaintPrompt(SKCanvas c, SKImageInfo info, PromptScene scene)
    {
        var page = new ChipPage(info);
        var at = new Dial(page);
        var t = DialTone.Current;
        c.Save();
        page.Enter(c);
        var a = new ChipArt(c, page);
        var inset = PromptInset(scene);
        PanelShape(a, at, inset);
        PanelTitle(a, at, inset, scene.Title);
        var (well, hint) = PromptAt(at, scene);
        for (var i = 0; i < hint.Count; i++) a.Text(hint[i], well.Left, AskTop + 5 + i * AskLine, t.Value);
        if (scene.Art is { } art)
        {
            var most = MathF.Min((ArtTall - 8) * 3 / art.Height, 120f * 3 / art.Width);
            a.Picture(art, new(0, 0, art.Width, art.Height), well.MidX, well.Top - ArtTall / 2 - (scene.Kind == PromptKind.Number ? 40 : 2), most >= 1 ? MathF.Floor(most) : most, standing: false);
        }

        void Sunk(SKRect r) => a.Plate([new(r.Left, r.Top), new(r.Right, r.Top), new(r.Right, r.Bottom), new(r.Left, r.Bottom)], new(t.Dark, t.Dark, t.Edge, 1));
        void Lit(float x0, float x1, float y0, float y1) => a.Plate([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)], DialPlate.Flat(PksmPaint.Mix(t.Edge, t.Dark, 0.5f)));
        SKRect up = SKRect.Empty, down = SKRect.Empty;
        var slots = new List<SKRect>();
        Func<float, int>? letterAt = null;
        var text = scene.Text;
        var from = Math.Clamp(scene.Cursor, 0, text.Length);
        var to = Math.Clamp(scene.Cursor + scene.Selection, 0, text.Length);
        switch (scene.Kind)
        {
            case PromptKind.Lines: Sunk(well); break;

            case PromptKind.Slots:
            {
                var count = scene.MaxLength ?? 8;
                var x0 = well.MidX - count * SlotPitch / 2;
                for (var i = 0; i < count; i++)
                {
                    var x = x0 + i * SlotPitch;
                    slots.Add(new(x, well.Top, x + SlotPitch, well.Bottom + 6));
                    if (scene.Selection > 0 && i >= from && i < to) Lit(x + 0.5f, x + SlotPitch - 0.5f, well.Top + 2, well.Bottom - 6);
                    var here = scene.Selection == 0 && i == Math.Clamp(scene.Cursor, 0, count - 1);
                    Lit(x + 2, x + SlotPitch - 2, well.Bottom - 4, well.Bottom - 2);
                    if (i < text.Length) a.Text(text[i].ToString(), x + SlotPitch / 2, well.Top + 16, t.Ink, 20, SKTextAlign.Center, Under);
                    if (here && scene.Caret) a.Plate([new(x + 2, well.Bottom - 4), new(x + SlotPitch - 2, well.Bottom - 4), new(x + SlotPitch - 2, well.Bottom - 1), new(x + 2, well.Bottom - 1)], DialPlate.Flat(t.Rim));
                }
                break;
            }

            case PromptKind.Number:
            {
                Sunk(well);
                var empty = text.Length == 0;
                var shown = empty ? scene.EmptyLabel ?? "" : text;
                var size = empty ? 24f : 36;
                while (size > 12 && ChipArt.Measure(shown, size) > well.Width - 24 - (scene.Unit is { Length: > 0 } u ? ChipArt.Measure(u, 16) : 0)) size -= 4;
                var wide = ChipArt.Measure(shown, size);
                if (scene.Selection > 0 && !empty) Lit(well.MidX - wide / 2 - 4, well.MidX + wide / 2 + 4, well.Top + 6, well.Bottom - 6);
                a.Text(shown, well.MidX, well.MidY, empty ? t.Label : t.Ink, size, SKTextAlign.Center, Under);
                if (scene.Unit is { Length: > 0 } unit) a.Text(unit, well.Left + 9, well.MidY + 4, t.Label, 16);
                if (scene.Caret && scene.Selection == 0 && !empty) Lit(well.MidX + wide / 2 + 2, well.MidX + wide / 2 + 4, well.Top + 9, well.Bottom - 9);
                (up, down) = (new(well.Left, well.Top - 34, well.Right, well.Top), new(well.Left, well.Bottom, well.Right, well.Bottom + 34));
                a.Plate([new(well.MidX - 11, well.Top - 9), new(well.MidX, well.Top - 21), new(well.MidX + 11, well.Top - 9)], DialPlate.Flat(t.Rim));
                a.Plate([new(well.MidX - 11, well.Bottom + 9), new(well.MidX + 11, well.Bottom + 9), new(well.MidX, well.Bottom + 21)], DialPlate.Flat(t.Rim));
                if (scene.Hint is { Length: > 0 } range) a.Text(range, well.MidX, well.Bottom + 36, t.Label, align: SKTextAlign.Center);
                break;
            }

            default:
            {
                Sunk(well);
                const float size = 16;
                var caret = ChipArt.Measure(text[..from], size);
                var shift = MathF.Max(0, caret - (well.Width - 24));
                var x = well.Left + 9 - shift;
                c.Save();
                c.ClipRect(new(well.Left + 4, well.Top, well.Right - 4, well.Bottom));
                if (scene.Selection > 0) Lit(x + caret - 1, x + ChipArt.Measure(text[..to], size) + 1, well.Top + 5, well.Bottom - 5);
                if (text.Length > 0) a.Text(text, x, well.MidY, t.Ink, size, shade: Under);
                else if (scene.EmptyLabel is { Length: > 0 } none) a.Text(none, x, well.MidY, t.Faint, size);
                if (scene.Caret && scene.Selection == 0) a.Plate([new(x + caret, well.Top + 5), new(x + caret + 1.4f, well.Top + 5), new(x + caret + 1.4f, well.Bottom - 5), new(x + caret, well.Bottom - 5)], DialPlate.Flat(t.Rim));
                c.Restore();
                if (scene.MaxLength is { } max) a.Text($"{text.Length} / {max}", well.Right, well.Bottom + 11, t.Label, align: SKTextAlign.Right);
                letterAt = device =>
                {
                    var on = device / page.Unit - x;
                    return Enumerable.Range(0, text.Length + 1).MinBy(i => MathF.Abs(ChipArt.Measure(text[..i], size) - on));
                };
                break;
            }
        }

        var keys = new List<(SKRect Where, DialHit Hit)>();
        var (battery, low) = BankChip.BatteryNow();
        KeyBar(a, at, [.. scene.Keys.Select(k => (k.Key == PromptCard.Dpad ? "▲" : k.Key, k.Label))], "", scene.Refused, true, battery, low, keys, scene.Refused is not null);
        c.Restore();
        SKRect Out(SKRect r) => r.IsEmpty ? r : ToDevice(page, r);
        return new PromptHits(ToDevice(page, new(at.X(at.Foot, inset), at.Top, at.Width, at.Foot + 60)), ToDevice(page, well), Out(up), Out(down), [.. slots.Select(Out)],
            [.. keys.Select(k => (k.Hit switch { { Kind: "key:▲" } => PromptCard.Dpad, { Kind: "key:LR", Index: < 0 } => "L", _ => k.Hit.Kind[4..] }, ToDevice(page, k.Where)))]) { LetterAt = letterAt };
    }

    // ── A question, or a menu ──────────────────────────────────────────────

    private const float AskTop = 45, AskLine = 15, AskLeast = 25, AskMost = 38;

    public static PadMenuHits PaintAsk(SKCanvas c, SKImageInfo info, PadMenuScene scene)
    {
        var page = new ChipPage(info);
        var at = new Dial(page);
        var t = DialTone.Current;
        c.Save();
        page.Enter(c);
        var a = new ChipArt(c, page);

        var columns = Math.Max(1, scene.Columns);
        var rows = (scene.Lines.Count + columns - 1) / columns;
        var pictured = scene.Lines.Any(l => l.Icon is not null || l.Glyph is { Length: > 0 });
        var detailed = scene.Lines.Any(l => l.Detail is { Length: > 0 });
        var before = pictured ? 48f : 20;
        var least = detailed ? 33f : AskLeast;
        var foot = at.Foot - 4;

        // As narrow as its words allow: the page beside it stays in sight.
        float inset = 0;
        List<string> message = [];
        var visible = 1;
        foreach (var wider in (float[])[0, -60, -120, -180, -240, -280])
        {
            inset = wider;
            var width = at.Width - at.X(AskTop + 50, inset + 20) - 10;
            message = string.IsNullOrEmpty(scene.Message) ? [] : [.. scene.Message.Split('\n').SelectMany(p => p.Length == 0 ? [""] : Wrap(p, width))];
            var top = AskTop + (message.Count == 0 ? 0 : message.Count * AskLine + 8);
            var column = (at.Width - 8 - at.X(Dial.CY, inset + 6)) / columns;
            var wordsFit = scene.Lines.All(l => ChipArt.Measure(l.Label, 16) <= column - before - 12 && (l.Detail is null || ChipArt.Measure(l.Detail) <= column - before - 8));
            if (wordsFit && top + Math.Min(rows, 3) * least <= foot) break;
        }

        // A message too long even so is read in pages.
        var fit = Math.Max(2, (int)((foot - AskTop - Math.Min(rows, 3) * least - 26) / AskLine));
        var pages = message.Count > fit + 1 ? (message.Count + fit - 1) / fit : 1;
        var shown = Math.Clamp(scene.MessagePage, 0, pages - 1);
        if (pages > 1) message = [.. message.Skip(shown * fit).Take(fit)];
        var tall = message.Count == 0 ? 0 : (pages > 1 ? fit * AskLine + 26 : message.Count * AskLine + 8);

        PanelShape(a, at, inset);
        PanelTitle(a, at, inset, scene.Title);

        var y = AskTop + 7;
        foreach (var line in message)
        {
            var heading = line.StartsWith(PadMenuScene.Heading, StringComparison.Ordinal);
            var text = heading ? line[PadMenuScene.Heading.Length..] : line;
            var x = at.X(y, inset + 20);
            var ink = heading ? t.Rim : t.Value;
            if (SymbolArt.Split(text) is { } sign)
            {
                SymbolArt.Draw(c, sign.Sign, x + 5, y, 11, ink);
                (x, text) = (x + 15, sign.Text);
            }
            a.Text(text, x, y, ink);
            y += AskLine;
        }
        if (pages > 1)
        {
            y = AskTop + fit * AskLine + 9;
            a.Key("LR", at.X(y, inset + 30), y, t.Key);
            a.Text($"Page {shown + 1} of {pages}", at.X(y, inset + 45), y, t.Label);
        }

        var lines = AskTop + tall;
        visible = Math.Max(1, Math.Min(rows, (int)((foot - lines) / least)));
        var pitch = Math.Clamp((foot - lines) / Math.Max(1, visible), least, AskMost);
        var hits = new List<(int, SKRect)>();
        var right = at.R(rows > visible ? 629 : 635);
        // One size for the whole list: the small one once most of its names need it.
        var wide = (right - at.X((lines + foot) / 2, inset + 6)) / columns - before + 2;
        var size = scene.Lines.Count(l => ChipArt.Measure(l.Label, 16) > wide) * 2 > scene.Lines.Count ? 12 : 16;
        for (var pass = 0; pass < 2; pass++)
            for (var i = scene.Scroll * columns; i < scene.Lines.Count && i < (scene.Scroll + visible) * columns; i++)
            {
                var on = i == scene.Cursor;
                if (on != (pass == 1)) continue;
                var row = i / columns - scene.Scroll;
                var mid = lines + pitch * (row + 0.5f);
                var whole = right - at.X(mid, inset + 6);
                var from = i % columns * whole / columns;
                AskRow(a, at, scene.Lines[i], inset + 6 + from, mid, pitch, columns == 1 ? right : at.X(mid, inset + 6) + from + whole / columns - 3, on, pictured, columns == 1 && row > 0 && i - 1 != scene.Cursor, size);
                hits.Add((i, ToDevice(page, SKRect.Create(at.X(mid, inset + 4) + from, mid - pitch / 2, whole / columns, pitch))));
            }
        if (rows > visible) Rail(a, _ => at.R(632), lines + 2, foot - 2, scene.Scroll / (float)rows, visible / (float)rows);

        var keys = new List<(SKRect Where, DialHit Hit)>();
        var (battery, low) = BankChip.BatteryNow();
        KeyBar(a, at, scene.Lines.Count == 0 ? [("B", scene.Leave)] : [("A", "Choose"), ("B", scene.Leave)], "", null, true, battery, low, keys);
        c.Restore();

        SKRect Of(string key) => ToDevice(page, keys.FirstOrDefault(k => k.Hit.Kind == "key:" + key).Where);
        return new PadMenuHits(ToDevice(page, new(at.X(at.Foot, inset), at.Top, at.Width, at.Foot)), hits, visible, Of("A"), Of("B"), pages,
            ToDevice(page, new(at.X(AskTop, inset), AskTop, at.Width, AskTop + tall)));
    }

    private static void AskRow(ChipArt a, Dial at, PadMenuLine line, float inset, float y, float pitch, float right, bool on, bool pictured, bool ruled, float size)
    {
        var t = DialTone.Current;
        if (on) a.Plate(DialArt.Bent(at, inset, right, y - pitch / 2 + 1, y + pitch / 2 - 1, 4), DialPlate.Gloss, shadow: true);
        else if (ruled) a.Fade(at.X(y - pitch / 2, inset + 4), right, y - pitch / 2);
        var ink = on ? t.Ink : t.Value;
        var shade = on ? Under : t.Shade;
        var x = at.X(y, inset + (pictured ? 20 : 0));
        if (line.Icon is { } game && line.Game) GameIcon(a, game, x + 1, y, MathF.Min(28, MathF.Floor(pitch - 5)));
        else if (line.Icon is { } mon && line.Mon) a.Picture(mon, new(0, 0, mon.Width, mon.Height), x, y, pitch > 30 ? 3 : 2, standing: false);
        else if (line.Name is { Length: > 0 } name && !PksmIcons.IsNative(name) && ChipArt.IconImage(name) is { } drawing)
            Tinted(a, drawing, x, y, on ? t.Ink : PksmPaint.Mix(t.Label, t.Value, 0.45f), pitch > 31 ? 1.6667f : 1.3333f);
        else if (line.Icon is { } image)
        {
            var most = MathF.Min(26, pitch - 5) * 3 / Math.Max(image.Width, image.Height);
            a.Picture(image, new(0, 0, image.Width, image.Height), x, y, most >= 1 ? MathF.Floor(most) : most, standing: false);
        }
        else if (line.Glyph is { Length: > 0 } glyph)
        {
            var c = line.Accent ?? t.Edge;
            a.Plate(DialArt.Lean(x - 9, x + 7, y - 8, y + 8, 3), new(PksmPaint.Mix(c, SKColors.White, 0.12f), PksmPaint.Mix(c, SKColors.Black, 0.25f), PksmPaint.Mix(c, SKColors.White, 0.35f), 1));
            if (glyph != "●") a.Text(glyph, x + 0.5f, y, SKColors.White, align: SKTextAlign.Center, shade: PksmPaint.Mix(c, SKColors.Black, 0.6f));
        }
        x = at.X(y, inset + (pictured ? 40 : 12));
        var label = line.Label;
        if (SymbolArt.Split(label) is { } sign)
        {
            SymbolArt.Draw(a.Canvas, sign.Sign, x + 5, y, 11, ink);
            (x, label) = (x + 16, sign.Text);
        }
        var under = line.Detail is { Length: > 0 };
        if (ChipArt.Measure(label, size) > right - x - 5) size = 12;
        a.Text(ChipArt.Fit(label, right - x - 5, size), x, y - (under ? 7 : 0), ink, size, shade: shade);
        if (under) a.Text(ChipArt.Fit(line.Detail!, right - x - 5), x + 1, y + 9, on ? PksmPaint.Mix(t.Ink, t.GlossBottom, 0.18f) : PksmPaint.Mix(t.Label, t.Value, 0.35f));
    }

    /// <summary>A drawing of 16 × 16 in one colour, its middle on a point, whole screen pixels to one of its own.</summary>
    internal static void Tinted(ChipArt a, SKImage image, float x, float y, SKColor ink, float scale)
    {
        var u = a.Page.Unit;
        var side = MathF.Max(1, MathF.Round(scale * u)) * 16 / u;
        using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(ink, SKBlendMode.SrcIn) };
        a.Canvas.DrawImage(image, SKRect.Create(MathF.Round((x - side / 2) * u) / u, MathF.Round((y - side / 2) * u) / u, side, side), ChipArt.Nearest, tint);
    }

    /// <summary>How far down a list the page is.</summary>
    private static void Rail(ChipArt a, Func<float, float> x, float top, float bottom, float from, float share)
    {
        var t = DialTone.Current;
        void Bar(float y0, float y1, SKColor color)
        {
            const int n = 10;
            var points = new DialPoint[(n + 1) * 2];
            for (var i = 0; i <= n; i++)
            {
                var y = y0 + (y1 - y0) * i / n;
                points[i] = new(x(y) + 3, y);
                points[2 * n + 1 - i] = new(x(y), y);
            }
            a.Plate(points, DialPlate.Flat(color));
        }
        Bar(top, bottom, PksmPaint.Mix(t.Line, t.Dark, 0.4f));
        var tall = MathF.Max(14, (bottom - top) * share);
        var y = top + MathF.Min(bottom - top - tall, (bottom - top) * from);
        Bar(y, y + tall, t.Edge);
    }

    // ── A long list ────────────────────────────────────────────────────────

    private const float PickTop = 69, PickFoot = 326;

    /// <summary>The page's grid and its disc, with nothing on it.</summary>
    private static void Blank(ChipArt a, Dial at)
    {
        var t = DialTone.Current;
        var page = at.Page;
        ScreenEdge.Grid(page.Unit, 4, 11, t.Page, t.Grid);
        a.Rect(0, -page.Spare - 1, page.Width + 1, 361 + page.Spare, t.Page);
        for (var x = 4f; x < page.Width; x += 11) a.Rect(x, -page.Spare - 1, x + 1, 361 + page.Spare, t.Grid);
        for (var y = -MathF.Ceiling(page.Spare / 11) * 11 + 4; y < 360 + page.Spare; y += 11) a.Rect(0, y, page.Width + 1, y + 1, t.Grid);
        a.Canvas.Save();
        a.Canvas.ClipRect(new SKRect(0, at.Top - 1, 150, at.Foot));
        Ring(a);
        for (var i = -7; i < 14; i++) Place(a, Dial.Wedge(i), new(t.PlaceTop, t.Panel, t.Line, 1), null);
        a.Canvas.Restore();
    }

    public static PickerHits PaintPick(SKCanvas c, SKImageInfo info, PickerScene scene)
    {
        var page = new ChipPage(info);
        var at = new Dial(page);
        var t = DialTone.Current;
        c.Save();
        page.Enter(c);
        var a = new ChipArt(c, page);
        Blank(a, at);
        var (k0, k1) = (EditLeft, K(at, EditRight));
        SidePanel(a, at);

        // Its title, how many there are, and the search under it.
        var size = 24f;
        while (size > 12 && ChipArt.Measure(scene.Title, size) > k1 - k0 - 80) size -= 4;
        var title = ChipArt.Fit(scene.Title, k1 - k0 - 80, size);
        var end = k0 + Dial.E(4) + ChipArt.Measure(title, size) + 27;
        a.Plate([new(k0 + Dial.E(4), 4, 4), new(end, 4, 4), new(end + 11, 37, 4), new(k0 + Dial.E(37), 37, 4)], DialPlate.Gloss, shadow: true);
        a.Text(title, k0 + Dial.E(20) + 11, 20, t.Ink, size, shade: Under);
        a.Text($"{scene.Count}", end + 20, 20, PksmPaint.Mix(t.Label, t.Value, 0.35f), shade: t.Shade);

        var chips = new List<SKRect>();
        var x = k1 + Dial.E(54);
        for (var i = scene.Chips.Count - 1; i >= 0; i--)
        {
            var chip = scene.Chips[i];
            var w = ChipArt.Measure(chip.Label) + 22;
            var plate = chip.On ? chip.Accent is { } accent ? Tinted(accent) : DialPlate.Gloss : DialPlate.Cold;
            a.Plate(DialArt.Lean(x - w, x - 4, 44, 64, 3), plate);
            a.Text(chip.Label, x - w / 2 - 0.5f, 54, chip.On && chip.Accent is null ? t.Ink : t.ColdInk, align: SKTextAlign.Center, shade: chip.On && chip.Accent is null ? Under : t.Shade);
            chips.Insert(0, SKRect.Create(x - w, 40, w, 28));
            x -= w;
        }
        var search = new SKRect(k0 + Dial.E(54), 44, x - 3, 64);
        a.Plate([new(k0 + Dial.E(44), 44, 3), new(x - 4, 44, 3), new(x - 1, 64, 3), new(k0 + Dial.E(64), 64, 3)], Deep);
        Icon(a, "art_search", search.Left + 15, 54, t.Label, 1);
        a.Text(ChipArt.Fit(scene.Query.Length > 0 ? scene.Query : "Search", search.Width - 34), search.Left + 28, 54, scene.Query.Length > 0 ? t.Value : t.Label);

        var pitch = scene.DetailRows ? 36f : 27;
        const float tall = PickFoot - PickTop;
        var most = MathF.Max(0, scene.Count * pitch - tall);
        var offset = Math.Clamp(scene.Offset, 0, most);
        var rows = new List<(int, SKRect)>();
        if (scene.Count == 0)
            a.Say(scene.Query.Length > 0 ? $"Nothing matches \"{scene.Query}\"." : "Nothing to pick here.", (k0 + k1) / 2, 180, t.Value, SKTextAlign.Center);
        else
        {
            c.Save();
            c.ClipRect(new SKRect(0, PickTop - 1, at.Width, PickFoot + 2));
            var (first, last) = (Math.Max(0, (int)(offset / pitch)), Math.Min(scene.Count - 1, (int)((offset + tall) / pitch)));
            for (var pass = 0; pass < 2; pass++)
                for (var i = first; i <= last; i++)
                {
                    if (i == scene.Cursor != (pass == 1)) continue;
                    var y = PickTop + i * pitch - offset;
                    PickRow(a, scene, scene.Line(i), k0, k1 - (most > 0 ? 8 : 0), y, y + pitch - 3, i == scene.Cursor);
                    rows.Add((i, ToDevice(page, new(k0 + Dial.E(y + pitch / 2), y, k1 + Dial.E(y + pitch / 2), y + pitch))));
                }
            c.Restore();
        }
        if (most > 0) Rail(a, y => k1 - 5 + Dial.E(y), PickTop, PickFoot, offset / (most + tall), tall / (most + tall));

        // What the cursor is on: the host's own card, or its picture and what is known of it.
        var side = SKRect.Empty;
        if (scene.Preview) side = ToDevice(page, new(PanelAt(at, 166, 8), 22, at.Width - 6, at.Foot - 6));
        else if (scene.Cursor >= 0 && scene.Cursor < scene.Count) PickTold(a, at, scene, scene.Line(scene.Cursor));

        var keys = new List<(SKRect Where, DialHit Hit)>();
        var (battery, low) = BankChip.BatteryNow();
        KeyBar(a, at, scene.Keys, "", null, true, battery, low, keys);
        c.Restore();
        if (!side.IsEmpty && scene.PaintPreview is { } paint)
        {
            var unit = info.Width / UiScale.DesignWidth;
            c.Save();
            c.Scale(unit);
            paint(c, new(side.Left / unit, side.Top / unit, side.Right / unit, side.Bottom / unit));
            c.Restore();
        }
        return new PickerHits(page.Unit, new(0, 0, info.Width, info.Height), ToDevice(page, new(k0 - 60, PickTop, k1, PickFoot)), rows, ToDevice(page, search),
            [.. chips.Select(r => ToDevice(page, r))], [.. keys.Select(k => (k.Hit.Kind[4..], ToDevice(page, k.Where)))], side, pitch, tall, most);
    }

    private static void SidePanel(ChipArt a, Dial at, float top = -1000)
    {
        var t = DialTone.Current;
        top = MathF.Max(top, at.Top - 20);
        var edge = new List<DialPoint>();
        for (var y = at.Foot + 20; y > top; y -= 8) edge.Add(new(PanelAt(at, y), y));
        edge.Add(new(PanelAt(at, top), top));
        edge.Add(new(at.Width + 20, top));
        edge.Add(new(at.Width + 20, at.Foot + 20));
        using var panel = DialArt.Path(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(edge));
        a.Plate(panel, new(t.Panel, t.Panel, t.Edge, 1.2f));
    }

    private static void PickRow(ChipArt a, PickerScene scene, PickerLine line, float k0, float k1, float top, float bottom, bool on)
    {
        var t = DialTone.Current;
        var m = (top + bottom) / 2;
        a.Plate(Dial.Arc(k0, k1, top, bottom, 3, 3, 3, 3), on ? DialPlate.Gloss : line.Muted ? Deep : DialPlate.Rest, shadow: on);
        var (x, right) = (k0 + Dial.E(m) + 11, k1 + Dial.E(m) - 9);
        var shade = on ? Under : t.Shade;
        if (scene.Icons)
        {
            if (line.Icon is { } icon)
            {
                using var pale = line.Muted && !on ? new SKPaint { Color = SKColors.White.WithAlpha(130) } : null;
                var most = (bottom - top - 2) * 3 / Math.Max(icon.Width, icon.Height);
                a.Picture(icon, new(0, 0, icon.Width, icon.Height), x + 13, m, most >= 1 ? MathF.Floor(most) : most, standing: false, pale);
            }
            x += 32;
        }
        if (line.Tag is { Length: > 0 } tag)
        {
            a.Text(tag, right, m, on ? t.Ink : line.TagColor ?? t.Best, align: SKTextAlign.Right, shade: shade);
            right -= ChipArt.Measure(tag) + 8;
        }
        if (line.Category is { } kind && scene.DrawCategory is { } draw)
        {
            // That plate is drawn on the app's own measure, three to one of this page's.
            a.Canvas.Save();
            a.Canvas.Translate(right - 24, m - 7);
            a.Canvas.Scale(1 / 3f);
            draw(a.Canvas, new(0, 0, 72, 42), kind);
            a.Canvas.Restore();
            right -= 30;
        }
        if (line.TypeId is { } type)
        {
            var w = ChipArt.Round(ChipArt.Measure(ChipArt.TypeName(type))) + 12;
            a.TypeTag(type, right - w, m - 7);
            right -= w + 7;
        }
        var under = line.Detail is { Length: > 0 } || line.Marks is { Count: > 0 };
        var name = line.Name == "(none)" ? "None" : line.Name;
        var ink = on ? t.Ink : line.Muted ? t.Faint : t.Value;
        var size = ChipArt.Measure(name, 16) <= right - x ? 16 : 12;
        a.Text(ChipArt.Fit(name, right - x, size), x, m - (under ? 7 : 0), ink, size, shade: shade);
        if (!under) return;
        x = RaisedStats(a, line, x + 1, m + 8, on);
        if (line.Detail is { Length: > 0 } detail) a.Text(ChipArt.Fit(detail, right - x), x, m + 8, on ? PksmPaint.Mix(t.Ink, t.GlossBottom, 0.15f) : PksmPaint.Mix(t.Label, t.Value, line.Muted ? 0.1f : 0.4f));
    }

    /// <summary>What it raises and lowers; returns where that ends.</summary>
    internal static float RaisedStats(ChipArt a, PickerLine line, float x, float y, bool on)
    {
        foreach (var (up, stat) in line.Marks ?? [])
        {
            var c = on ? DialTone.Current.Ink : up ? Pksm.Legal : Pksm.Illegal;
            a.Glyph(up ? DialArt.Up : DialArt.Down, x, y - 1, c);
            a.Text(stat, x + 8, y, c);
            x += 16 + ChipArt.Measure(stat);
        }
        return x;
    }

    private static void PickTold(ChipArt a, Dial at, PickerScene scene, PickerLine line)
    {
        var t = DialTone.Current;
        var y = 40f;
        if (line.Icon is { } icon)
        {
            var most = MathF.Floor(80f * 3 / Math.Max(icon.Width, icon.Height));
            a.Picture(icon, new(0, 0, icon.Width, icon.Height), (PanelAt(at, 60) + at.Width) / 2, 62, Math.Clamp(most, 1, 8), standing: false);
            y = 124;
        }
        var left = PanelAt(at, 166, 14);
        var room = at.Width - left - 8;
        var name = line.Name == "(none)" ? "None" : line.Name;
        var size = 20f;
        while (size > 12 && ChipArt.Measure(name, size) > room) size -= 4;
        a.Text(ChipArt.Fit(name, room, size), left, y, t.Rim, size, shade: t.Shade);
        y += 22;
        if (line.TypeId is { } type)
        {
            a.TypeTag(type, left, y - 7);
            y += 22;
        }
        if (line.Marks is { Count: > 0 })
        {
            RaisedStats(a, line, left, y, false);
            y += 18;
        }
        if (line.Detail is not { Length: > 0 } detail) return;
        foreach (var words in Wrap(detail, room).Take(10))
        {
            a.Text(words, left, y, t.Value);
            y += 15;
        }
    }
}
