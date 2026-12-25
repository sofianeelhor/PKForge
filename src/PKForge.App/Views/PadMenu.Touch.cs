using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// The same menus for the fingers. A question leans over the page, its answers two plates along the foot, the safe one
// under the right thumb; a list has its name at the left and its rows at the right, one touch takes one.
public sealed partial class PadMenu
{
    private static readonly string[] Dismissals = ["Not now", "Keep it", "No", "No, random", KeepEditing], Throws = ["Release", "Delete", "Throw", "Remove", "Discard", "Don't save", "Empty", "Clear", "Erase", "Let it go", "Reset", "Drop"];
    private const string KeepEditing = "Keep editing";

    private readonly bool _touch = TouchMode.On;
    private readonly bool _marks;
    private TouchBoard? _board;
    private LeanList? _list;
    private bool _byPad, _placed;

    private static bool Dismisses(string label) => label == "Cancel" || label.StartsWith("Cancel (", StringComparison.Ordinal) || Dismissals.Contains(label);

    private static bool Loses(string label) => label != "Release order" && Throws.Any(word => label.StartsWith(word, StringComparison.Ordinal));

    /// <summary>One or two answers, or whether to save before leaving: plates, not a list.</summary>
    private bool Asks => _options.Length switch
    {
        1 => _options[0].Label is "OK" or "Close",
        2 => Dismisses(_options[1].Label) || _options[1].Label == "Close",
        3 => _options[2].Label == KeepEditing,
        _ => false,
    };

    private void PaintTouch(TouchArt a)
    {
        a.Cover();
        if (Asks) PaintAsk(a);
        else PaintList(a);
    }

    // ── A question ─────────────────────────────────────────────────────────

    private void PaintAsk(TouchArt a)
    {
        var y = a.Asked(_title);
        var lines = (_message ?? "").Split('\n').Where(l => l.Trim().Length > 0).Select(l => SymbolArt.Split(l) switch
        {
            { Sign: '✓' } sign => (sign.Text, 1),
            { Sign: '✗' } sign => (sign.Text, -1),
            _ => (Text(l), 0),
        }).ToList();
        if (a.TellsAll(lines, y)) a.Told(lines, y);
        else PaintLong(a, y);

        // The one that changes nothing is under the right thumb; a message is closed there too.
        int[] order = _options.Length == 3 ? [1, 2, 0] : _options.Length == 2 && _options[1].Label == "Close" ? [1, 0] : [.. Enumerable.Range(0, _options.Length)];
        a.Answers([.. order.Select((i, at) =>
        {
            var option = _options[i];
            var lit = _byPad ? i == _index : at == order.Length - 1;
            var loses = !Dismisses(option.Label) && Loses(option.Label);
            return new TouchArt.Answer(option.Label, null, lit ? TouchLook.Lit : loses ? TouchLook.Red : TouchLook.Cold, () => Close(option.Label), option.Detail ?? "");
        })]);
    }

    private static string Text(string line) => line.StartsWith(PadMenuScene.Heading, StringComparison.Ordinal) ? line[PadMenuScene.Heading.Length..] : line;

    /// <summary>More to read than there is room for: the finger moves it.</summary>
    private void PaintLong(TouchArt a, float top)
    {
        const float pitch = 17;
        var room = a.P.Width - 70 - a.Leans(top, 20);
        var rows = Wrapped(room);
        (_list ??= new(_host.Dispatcher)).Room = (top - 4, a.ToldFoot);
        _list.Paint(a, y => a.Leans(y, 14), a.P.Width - 43, rows.Count, pitch, i => rows[i], (b, i, _, _, y0, y1) => Line(b, rows[i], a.Leans(top, 20), (y0 + y1) / 2 + 1), _ => null);
    }

    private IReadOnlyList<string> Wrapped(float room) => string.IsNullOrEmpty(_message) ? []
        : [.. _message.Split('\n').SelectMany(l => l.Length == 0 ? [""] : l.StartsWith(PadMenuScene.Heading, StringComparison.Ordinal) ? [l] : SaveDial.Wrap(l, room))];

    private static void Line(TouchArt a, string line, float x, float y)
    {
        var t = DialTone.Current;
        var ink = line.StartsWith(PadMenuScene.Heading, StringComparison.Ordinal) ? t.Rim : t.Value;
        var text = Text(line);
        if (SymbolArt.Split(text) is { } sign)
        {
            SymbolArt.Draw(a.A.Canvas, sign.Sign, x + 5, y, 11, ink);
            (x, text) = (x + 15, sign.Text);
        }
        a.A.Text(text, x, y, ink, shade: t.Shade);
    }

    // ── A list ─────────────────────────────────────────────────────────────

    // Cancel is the way back in the corner.
    private int[]? _rows;
    private int[] Rows => _rows ??= [.. Enumerable.Range(0, _options.Length).Where(i => !(i == _options.Length - 1 && _options[i].Label == "Cancel"))];

    private void PaintList(TouchArt a)
    {
        var (p, t) = (a.P, DialTone.Current);
        var (w, h) = (p.Width, p.Height);
        float Z(float y) => 236 + (h - y) * 120 / h;
        a.Layer("side", _messagePage, b =>
        {
            b.A.Plate([new(-4, -4), new(Z(-4), -4), new(Z(h + 4), h + 4), new(-4, h + 4)], new(t.Dark, t.Dark, t.GlossTop, 2));
            var large = ChipArt.Measure(_title, 24) <= Z(40) - 76;
            var name = TouchArt.Words(_title, Z(60) - 76, 3, large || SaveDial.Wrap(_title, (Z(60) - 76) / 2).Count() <= 2 ? 24 : 12);
            var y = 24f;
            foreach (var line in name)
            {
                b.A.Text(line, 61, y, t.Rim, name.Count == 1 && !large ? 12 : large || name.Count <= 2 ? 24 : 12, shade: t.Shade);
                y += 28;
            }
            var lines = Wrapped(Z(h * 0.6f) - 34);
            y = MathF.Max(y + 6, 62);
            var fit = Math.Max(3, (int)((h - 12 - y) / 16));
            var pages = lines.Count > fit ? (lines.Count + fit - 4) / (fit - 3) : 1;
            if (pages > 1) fit -= 3;
            foreach (var line in lines.Skip(_messagePage % pages * fit).Take(fit))
            {
                Line(b, line, 16, y);
                y += 16;
            }
            if (pages > 1) b.Button([new(8, h - 50, 1), new(Z(h - 50) - 8, h - 50, 1), new(Z(h - 8) - 8, h - 8, 1), new(8, h - 8, 1)], $"Page {_messagePage % pages + 1} of {pages}", null, () => _messagePage = (_messagePage + 1) % pages);
        });
        _list ??= new(_host.Dispatcher);
        var rows = Rows;
        var detailed = rows.Any(i => _options[i].Detail is { Length: > 0 });
        // A few are as tall as the thumb likes, and stand where it is.
        var tall = rows.Length * 63 + 8 <= h ? 63f : detailed ? 51 : 45;
        var all = rows.Length * tall + 8;
        _list.Room = all < h ? (MathF.Round((h - all) / 2), MathF.Round((h - all) / 2) + all) : null;
        var at = Math.Max(0, Array.IndexOf(rows, _index));
        if (!_placed) _list.Set(_marks ? at * tall - (h - tall) / 2 : 0);
        else if (_follow) _list.Reveal(at, tall, h);
        (_placed, _follow) = (true, false);
        _list.Paint(a, Z, w - 43, rows.Length, tall, i => (i, Lit(rows[i])), (b, i, z, right, y0, y1) => Row(b, rows[i], z, right, y0, y1), i => () => Close(_options[rows[i]].Label));
        a.Back(() => Close(null));
    }

    // The one it has now, until a pad's cursor goes elsewhere.
    private bool Lit(int i) => (_byPad || _marks) && i == _index;

    private void Row(TouchArt a, int i, Func<float, float> z, float right, float y0, float y1)
    {
        var (t, option, line, on) = (DialTone.Current, _options[i], _lines[i], Lit(i));
        var red = !on && Loses(option.Label);
        var from = on ? -8 : 10;
        a.A.Plate([new(z(y0) + from, y0, 1), new(right + (y1 - y0) / 3, y0, 1), new(right, y1, 1), new(z(y1) + from, y1, 1)], red ? TouchArt.Danger : on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        var m = (y0 + y1) / 2;
        var (x, end) = (z(m) + 24, right + (y1 - m) / 3 - 10);
        var ink = red ? TouchArt.DangerInk : on ? t.Ink : t.Rim;
        var shade = on ? SaveDial.Under : t.Shade;
        if (_lines.Any(l => l.Icon is not null || l.Glyph is { Length: > 0 }))
        {
            Cap(a, line, x + 16, m, red || on ? ink : t.ColdInk);
            x += 44;
        }
        var under = option.Detail is { Length: > 0 };
        var up = m - (under ? 9 : 0);
        var (name, size) = TouchArt.Sized(option.Label, end - x - 4);
        if (option.Accent is { } accent && line.Icon is null && line.Glyph is null && !on) ink = PksmPaint.Mix(accent.ToSKColor(), t.Rim, 0.25f);
        a.A.Text(name, x + (m - up) / 3, up, ink, size, shade: shade);
        if (under) a.A.Text(ChipArt.Fit(option.Detail!, end - x), x - 4, m + 15, on || red ? ink : TouchArt.Soft, shade: shade);
    }

    private static void Cap(TouchArt a, PadMenuLine line, float x, float y, SKColor ink)
    {
        // The four squares are More's, and nothing else's.
        if (line.Name == "all") return;
        if (line is { Icon: { } game, Game: true }) { SaveDial.GameIcon(a.A, game, x, y, 34); return; }
        if (line is { Name: { Length: > 0 } name, Mon: false } && !PksmIcons.IsNative(name) && ChipArt.IconImage(name) is { } drawing) { SaveDial.Tinted(a.A, drawing, x, y, ink, 2); return; }
        if (line.Icon is { } image)
        {
            var most = 34 * a.P.Unit / Math.Max(image.Width, image.Height);
            a.A.Picture(image, new(0, 0, image.Width, image.Height), x, y, (most >= 1 ? MathF.Floor(most) : most) * 3 / a.P.Unit, standing: false);
        }
        else if (line.Glyph is { Length: > 0 } glyph) a.A.Text(glyph, x, y, line.Accent is { } c ? PksmPaint.Mix(c, ink, 0.25f) : ink, 24, SKTextAlign.Center, DialTone.Current.Shade);
    }
}
