using System.Globalization;
using PKForge.Chrome;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The story's switches for two thumbs: their sections under the left one, a line each across the page, and at the end
/// of every line, on the right wheel's rim, its own switch or its value.
/// </summary>
internal sealed partial class FlagsWindow
{
    private const float RowsTop = 48, RowPitch = 46;

    private TouchList? _rows;
    private WheelRail? _rail;
    private IReadOnlyList<EventEntry>? _painted;
    private string _aimed = "";

    protected override void Closing() => _rows?.Free();

    protected override void PaintTouch(TouchArt a, EditScene s)
    {
        var p = a.P;
        a.Ground();
        a.A.Plate(p.Slice(true, 1, p.Radius + 3, -90, 90, 0, 0), DialPlate.Flat(DialTone.Current.Shade));
        a.A.Plate(p.Slice(true, 1, p.Hub, -90, 90, 0, 0), DialPlate.Flat(DialTone.Current.Dark));
        if (_shown.Count == 0) a.A.Text(ChipArt.Fit(s.Empty ?? "", p.Width - 340), Parts.Left + 20, p.Cy, DialTone.Current.Value, shade: DialTone.Current.Shade);
        else PaintLines(a);
        PaintTop(a);
        TouchLeft(a, s);
        a.Back(GoesBack);
    }

    private void PaintTop(TouchArt a)
    {
        var changed = Source.Count(e => e.Changed);
        var small = _status.Length > 0 ? _status : $"{_shown.Count:N0} shown{(changed > 0 ? $", {changed} changed" : "")}";
        a.Title(_onValues ? "Story values" : "Story flags", 109, 134, small);
        // What a wider page has over goes to the search.
        var wide = 109 + MathF.Min(90, a.P.Width - TouchPage.Wide);
        var x = 244f;
        a.Search(x, x + wide, _query, () => Safely(() => Run(SearchAsync)));
        x += wide + 4;
        if (_values.Count > 0)
        {
            foreach (var (word, values) in new[] { ("Switches", false), ("Values", true) })
            {
                var end = x + ChipArt.Measure(word) + 24;
                a.Button(ToolPieces.Strip(x, end - 3), word, null, values == _onValues ? null : () => Safely(() =>
                {
                    (_onValues, _page) = (values, 0);
                    Find();
                    Build();
                }), values == _onValues ? TouchLook.Lit : TouchLook.Cold);
                x = end;
            }
            x += 8;
        }
        x = a.Flip(x, "Changed", _changedOnly, () => Safely(() => { _changedOnly = !_changedOnly; Find(); Build(); }));
        a.Flip(x, "Unnamed", _unnamed, () => Safely(() => { _unnamed = !_unnamed; Find(); Build(); }));
    }

    private Action Act(EventEntry entry) => () => Safely(() =>
    {
        if (_readOnly) return;
        // The line as it was painted: one of the same place that took its room since is another.
        if (_shown.FirstOrDefault(e => e.Kind == entry.Kind && e.Bank == entry.Bank && e.Index == entry.Index) is not { } now || now.Value != entry.Value) return;
        _status = "";
        Run(() => now.Kind == EventEntryKind.Flag ? ToggleFlagAsync(now) : EditWorkAsync(now));
    });

    private void PaintLines(TouchArt a)
    {
        var p = a.P;
        // As wide as the screen: the rail stands on the right wheel's side, not on the left one's.
        var on = ByPad && At("f") is { } at ? at : -1;
        var rows = new TouchRows(Parts.Left + 1, p.Width + 100, RowsTop, p.Height, _shown.Count, RowPitch, i => (_shown[i], i == on), (b, i, y) => PaintLine(b, i, y, i == on));
        _rows ??= new(_host.Dispatcher);
        _rail ??= new(_rows);
        // Another section, search or filter begins at its head; the pad's cursor comes in sight.
        if (_painted is null || _painted.Count != _shown.Count || _painted.Count > 0 && (_painted[0].Index, _painted[0].Kind) != (_shown[0].Index, _shown[0].Kind)) _rows.Set(0);
        _painted = _shown;
        if (on >= 0 && _aimed != _cursor) _rows.Reveal(rows, on);
        _aimed = _cursor;
        _rows.Paint(a, rows);
        a.A.Canvas.Save();
        a.A.Canvas.ClipRect(new(p.Width - 200, RowsTop - 2, p.Width + 1, p.Height + 1));
        for (var i = rows.RowAt(_rows.Offset); i < _shown.Count; i++)
        {
            var y = RowsTop + i * RowPitch - _rows.Offset;
            if (y > p.Height) break;
            PaintEnd(a, _shown[i], y);
        }
        a.A.Canvas.Restore();
        _rail.Paint(a, rows);
    }

    private void PaintLine(TouchArt a, int i, float y, bool on)
    {
        var (p, t, entry) = (a.P, DialTone.Current, _shown[i]);
        var m = y + (RowPitch - TouchPage.Gap) / 2;
        var lit = entry.Kind != EventEntryKind.Flag || entry.IsOn;
        var shape = TouchPage.Band(v => Parts.Left + 1 + p.E(v), v => p.Before(v, 36), y, y + RowPitch - TouchPage.Gap);
        a.A.Plate(shape, on ? DialPlate.Gloss : lit ? new(PksmPaint.Mix(t.ColdTop, t.Panel, 0.5f), PksmPaint.Mix(t.ColdBottom, t.Panel, 0.5f), t.Line, 1) : DialPlate.Rest);
        var (left, right) = TouchArt.Across(shape, m);
        var end = right - 14;
        a.A.Text(entry.Id, end, m, on ? t.Ink : t.Faint, align: SKTextAlign.Right);
        end -= MathF.Max(36, ChipArt.Measure(entry.Id) + 8);
        var aside = entry.Changed ? $"was {(entry.Kind == EventEntryKind.Flag ? entry.Original != 0 ? "on" : "off" : entry.Original.ToString(CultureInfo.InvariantCulture))}" : _page == 0 ? Short(entry.Category) : "";
        a.A.Text(aside, end, m, entry.Changed ? t.Best : TouchArt.Soft, align: SKTextAlign.Right);
        if (aside.Length > 0) end -= ChipArt.Measure(aside) + 10;
        a.A.Text(ChipArt.Fit(entry.DisplayName, end - left - 16), left + 16, m, on ? t.Ink : lit ? t.Rim : t.Value, shade: t.Shade);
        if (!_readOnly) a.Hit(shape, Act(entry));
    }

    // Its switch, or what it holds: a slice as high as the line, turned like the wheel.
    private void PaintEnd(TouchArt a, EventEntry entry, float y)
    {
        var (p, t) = (a.P, DialTone.Current);
        float Turned(float v) => MathF.Asin(Math.Clamp((v - p.Cy) / p.Radius, -0.99f, 0.99f)) * 180 / MathF.PI;
        var (from, to) = (Turned(y), Turned(y + RowPitch - 1));
        var flag = entry.Kind == EventEntryKind.Flag;
        var shape = p.Slice(true, p.Hub, p.Radius, from, to);
        a.A.Plate(shape, flag && entry.IsOn ? TouchArt.Fine : _readOnly || flag ? new(t.Dark, t.Dark, _readOnly ? null : t.Edge, 1) : DialPlate.Cold);
        var c = (from + to) / 2;
        var middle = p.At(true, (p.Hub + p.Radius) / 2, c);
        var (word, size) = TouchArt.Sized(flag ? entry.IsOn ? "On" : "Off" : entry.Value.ToString(CultureInfo.InvariantCulture), 76);
        a.A.Canvas.Save();
        a.A.Canvas.RotateDegrees(-c, middle.X, middle.Y);
        a.A.Text(word, middle.X, middle.Y + 1, flag && entry.IsOn ? t.Rim : t.ColdInk, size, SKTextAlign.Center, t.Shade);
        a.A.Canvas.Restore();
        // Under the page's top line it is not touched.
        if (!_readOnly && y + RowPitch > RowsTop + 12) a.Hit(shape, Act(entry));
    }
}
