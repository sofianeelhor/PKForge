using SkiaSharp;

namespace PKForge.App.Views;

// The packs for the fingers: a shelf each, with what it can do on it.
public sealed partial class SpritePackScreen
{
    private TouchBoard? _board;
    private PadFrame? _frame;

    private TouchBoard Board => _board ??= new(_canvas, Redraw) { Busy = () => _busyMenu || _isClosed };

    private void PaintTouch(TouchArt a)
    {
        var s = new LeanSheet(a);
        var t = DialTone.Current;
        a.Ground();
        a.Title("Sprite packs", 62, 300);
        if (!string.IsNullOrEmpty(_note))
        {
            var (told, size) = TouchArt.Sized(_note, s.Width - 330);
            a.A.Text(told, s.Width - 16, 25, t.Rim, size, SKTextAlign.Right, t.Shade);
        }
        var tall = MathF.Min(138, 300f / Math.Max(1, _packs.Count));
        for (var i = 0; i < _packs.Count; i++) Shelf(s, i, 54 + i * tall, 54 + (i + 1) * tall - 6);
        a.Back(Close);
        _frame?.Paint(a);
    }

    private void Shelf(LeanSheet s, int index, float y0, float y1)
    {
        var (a, t, m) = (s.A, DialTone.Current, (y0 + y1) / 2);
        var card = Card(_packs[index]);
        var (pack, running) = (_packs[index], card.Progress is not null);
        s.Plate(-20, s.Out, y0, y1, TouchLook.Read, null);
        var x = MathF.Max(10, LeanSheet.Q(-20, m) + 16);

        // A few of its own pictures, at the size they were drawn or an exact multiple.
        var unit = a.Page.Unit;
        var shown = card.Samples.Take(4).ToList();
        foreach (var image in shown)
        {
            if (image is not null)
            {
                var room = MathF.Min(58 * unit / image.Width, s.V(y1 - y0 - 34) * unit / image.Height);
                var k = room >= 1 ? MathF.Floor(room) : room;
                var (w, h) = (image.Width * k / unit, image.Height * k / unit);
                a.Canvas.DrawImage(image, SKRect.Create(MathF.Round((x + 29 - w / 2) * unit) / unit, MathF.Round((s.V(m) + 24 - h) * unit) / unit, w, h), k >= 1 ? ChipArt.Nearest : ChipArt.Soft);
            }
            x += 62;
        }
        x += 12;
        var last = s.End(m) - 158;
        var cut = last - 119;
        var end = LeanSheet.Q(cut, m) - 16;
        var (name, size) = TouchArt.Sized(card.Name, end - x);
        a.Text(name, x, s.V(m) - 30, t.Rim, size, shade: t.Shade);
        var about = TouchArt.Words(card.About, end - x, 2);
        for (var i = 0; i < about.Count; i++) a.Text(about[i], x, s.V(m) - 9 + i * 14, TouchArt.Soft, shade: t.Shade);
        var y = s.V(m) + 27;
        if (card.Progress is { } part)
        {
            a.Text(ChipArt.Fit(card.ProgressText ?? "", end - x), x, y, t.Rim, shade: t.Shade);
            const float bar = 6;
            a.Rect(x, y + 10, end, y + 10 + bar, t.Line);
            a.Rect(x, y + 10, x + (end - x) * (float)part, y + 10 + bar, t.GlossTop);
        }
        else a.Text(ChipArt.Fit($"{card.StateText} · {card.Size}", end - x), x, y, t.ColdInk, shade: t.Shade);

        // Deleting stands left of the way on, away from the thumb.
        var (top, foot) = (m - 26, m + 26);
        var busy = _running is not null;
        if (!busy && pack.Installed) s.Act(cut, cut + 116, top, foot, "px_delete", "Delete", () => { _cursor = index; _ = DeleteAsync(); }, look: TouchLook.Red);
        if (!pack.Installed || running)
            s.Act(last, s.Out, top, foot, running ? null : "px_update", running ? "Stop" : "Download",
                busy && !running ? null : () => { _cursor = index; Primary(); }, look: running ? TouchLook.Cold : TouchLook.Lit, large: true);
    }
}
