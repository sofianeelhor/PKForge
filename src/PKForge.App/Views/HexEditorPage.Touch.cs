using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The bytes for two thumbs: the left one turns the pages, a finger on a byte takes it, and the sixteen keys under
/// the right thumb write it, one digit then the other.
/// </summary>
public sealed partial class HexEditorPage
{
    private const int TouchColumns = 8;
    private const float TableTop = 43, RowsTop = 62, RowTall = 42;

    private readonly TouchWheel _pages = new("pages", false);
    private TouchBoard? _board;
    private RowsGrip? _drag;
    // The first row on the page, of eight bytes each.
    private int _top;
    // The byte whose second digit is awaited, or -1.
    private int _half = -1;
    // What each byte written was before; null: as in the save.
    private readonly Stack<(int Offset, byte? Was)> _past = [];
    // A menu is on its way: a second touch must not open another.
    private bool _asking;

    private static bool ByTouch => TouchMode.On;

    private TouchBoard Board => _board ??= new(_canvas, () => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface))
    {
        Busy = () => _asking || _committing,
        Swiped = PageMove,
    };

    /// <summary>The page's own bar and margins are the pad's.</summary>
    private void Restyle()
    {
        _finger.Drop();
        _board?.Drop();
        _half = -1;
        _body.Padding = ByTouch ? new Thickness(0) : new Thickness(14, 12, 14, 8);
        _footer.IsVisible = !ByTouch;
        if (ByTouch) StatusToast.RaiseIn(_host);
        else _rows = 12;
        See();
        RefreshChrome();
    }

    /// <summary>What a button opens; a finger must not take another byte meanwhile.</summary>
    private void Begin(Func<Task> command)
    {
        if (ByTouch) Once(command);
        else command().Observe("hex", error => _viewModel.Status = Domain.ErrorText.Plain(error));
    }

    private async void Once(Func<Task> command)
    {
        if (_asking) return;
        _asking = true;
        try { await command(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("hex", "The byte editor could not do it", error);
            _viewModel.Status = Domain.ErrorText.Plain(error);
        }
        finally { _asking = false; }
        _canvas.InvalidateSurface();
    }

    private int LastTop => Math.Max(0, (_bytes.Length + TouchColumns - 1) / TouchColumns - _rows);

    /// <summary>The byte the cursor is on comes in sight.</summary>
    private void See()
    {
        if (!ByTouch) return;
        var row = _offset / TouchColumns;
        if (row < _top || row >= _top + _rows) _top = row / _rows * _rows;
        _top = Math.Clamp(_top, 0, LastTop);
    }

    private void TurnPage(int by)
    {
        var top = Math.Clamp(_top + by * _rows, 0, LastTop);
        if (top == _top) return;
        _offset = Math.Clamp(_offset + (top - _top) * TouchColumns, 0, _bytes.Length - 1);
        (_top, _half) = (top, -1);
        RefreshChrome();
    }

    private void Take(int offset)
    {
        (_offset, _half) = (offset, -1);
        RefreshChrome();
    }

    /// <summary>A key: the byte's first digit, then its second.</summary>
    private void Write(int digit)
    {
        // The rows were turned away from it: it comes back first, so that what is written is seen.
        if (_offset / TouchColumns is var row && (row < _top || row >= _top + _rows)) { See(); RefreshChrome(); return; }
        var value = ByteAt(_offset);
        if (_half == _offset)
        {
            _half = -1;
            Stage(_offset, (byte)(value & 0xF0 | digit));
            return;
        }
        _past.Push((_offset, _edits.TryGetValue(_offset, out var staged) ? staged : null));
        _half = _offset;
        Stage(_offset, (byte)(digit << 4 | value & 0x0F));
    }

    private void UndoOne()
    {
        _half = -1;
        while (_past.TryPop(out var last))
        {
            var before = ByteAt(last.Offset);
            var was = last.Was ?? _bytes[last.Offset];
            // Written the same again: that was no change to take back.
            if (before == was) continue;
            _offset = last.Offset;
            See();
            Stage(last.Offset, was);
            return;
        }
        RefreshChrome();
    }

    // ── Painting ───────────────────────────────────────────────────────────

    private void PaintTouch(TouchArt a)
    {
        var p = a.P;
        _rows = Math.Max(1, (int)((p.Height - RowsTop - 4) / RowTall));
        _top = Math.Clamp(_top, 0, LastTop);
        a.Ground();
        var (left, right) = (p.Left + 1, p.Width - 208);
        a.Layer("table", (_top, _rows, _offset, _edits.Count, _stamp), b => Table(b, left, right), new(left + p.E(p.Height) - 6, 0, right + 6, p.Height + 1));
        var pitch = (right - left - 114) / TouchColumns;
        for (var row = 0; row < _rows; row++)
            for (var column = 0; column < TouchColumns; column++)
            {
                var offset = (_top + row) * TouchColumns + column;
                if (offset >= _bytes.Length) break;
                var x = left + 49 + column * pitch;
                a.Hit(p.Bent(x, x + pitch, RowsTop + row * RowTall, RowsTop + (row + 1) * RowTall, 0), () => Take(offset));
            }
        a.Grip(p.Bent(left, right, TableTop, p.Height, 0), _drag ??= new(this));

        Keys(a, right + 12);

        void Turning(TouchArt b, int way)
        {
            var angle = way * p.Step * 2;
            b.A.Around(p.At(false, p.Radius - 43, angle), angle, () =>
            {
                b.A.Canvas.Save();
                b.A.Canvas.Translate(0, -9);
                b.A.Canvas.RotateDegrees(90);
                TouchArt.Chevron(b.A, 0, 0, way, DialTone.Current.ColdInk, 9);
                b.A.Canvas.Restore();
                b.A.Text(way < 0 ? "Previous" : "Next", 0, 14, DialTone.Current.ColdInk, align: SKTextAlign.Center, shade: DialTone.Current.Shade);
            });
        }
        _pages.Paint(a,
        [
            new("Previous", null, _top > 0 ? () => TurnPage(-1) : null, _top > 0 ? TouchLook.Cold : TouchLook.Off) { Face = (b, _, _) => Turning(b, -1), FaceKey = -1 },
            new("Jump", "art_search", () => Once(JumpAsync)),
            new("Next", null, _top < LastTop ? () => TurnPage(1) : null, _top < LastTop ? TouchLook.Cold : TouchLook.Off) { Face = (b, _, _) => Turning(b, 1), FaceKey = 1 },
        ], "pages");
        a.Back(() => Once(CloseAsync));
        var end = a.NamePlate("Bytes", 98 - p.E(6), 120);
        var t = DialTone.Current;
        var pages = (LastTop + _rows - 1) / _rows + 1;
        a.A.Text($"Page {(_top == LastTop ? pages : _top / _rows + 1).ToString("N0", CultureInfo.InvariantCulture)} of {pages.ToString("N0", CultureInfo.InvariantCulture)}", end + 10, 15, t.Value, shade: t.Shade);
        a.A.Text($"{_bytes.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes", end + 10, 30, TouchArt.Soft, shade: t.Shade);
    }

    // Counts what was written, so the table is painted again.
    private int _stamp;

    private void Table(TouchArt a, float left, float right)
    {
        var (t, d, p) = (DialTone.Current, a.A, a.P);
        var foot = RowsTop + _rows * RowTall + 2;
        d.Plate(p.Bent(left - 3, right + 3, TableTop - 3, foot + 3, 0), DialPlate.Flat(t.Shade));
        d.Plate(p.Bent(left, right, TableTop, foot, 0), new(t.Panel, t.Panel, t.Edge, 1));
        var pitch = (right - left - 114) / TouchColumns;
        var zero = PksmPaint.Mix(t.Label, t.Dark, 0.55f);
        d.Text("Offset", left + 7 + p.E(53), 53, t.Label);
        for (var column = 0; column < TouchColumns; column++)
            d.Text(column.ToString(CultureInfo.InvariantCulture), left + 49 + (column + 0.5f) * pitch + p.E(53), 53, column == _offset % TouchColumns ? t.Rim : t.Label, align: SKTextAlign.Center);
        for (var row = 0; row < _rows; row++)
        {
            var first = (_top + row) * TouchColumns;
            if (first >= _bytes.Length) break;
            var y0 = RowsTop + row * RowTall;
            var y = y0 + RowTall / 2;
            var here = _offset / TouchColumns == _top + row;
            d.Plate(p.Bent(left + 1, right - 1, y0, y0 + RowTall, 0), DialPlate.Flat(here ? PksmPaint.Mix(t.Panel, t.ColdTop, 0.55f) : row % 2 == 0 ? t.Dark : t.Panel));
            d.Text(first.ToString(_bytes.Length > 0xFFFFF ? "X6" : "X5", CultureInfo.InvariantCulture), left + 7 + p.E(y), y + 1, here ? t.Rim : TouchArt.Soft, shade: t.Shade);
            for (var column = 0; column < TouchColumns && first + column < _bytes.Length; column++)
            {
                var offset = first + column;
                var (value, on, edited) = (ByteAt(offset), offset == _offset, _edits.ContainsKey(offset));
                var x = left + 49 + column * pitch + p.E(y);
                if (on) d.Plate((DialPoint[])[new(x + pitch / 2 - 19, y0, 1), new(x + pitch / 2 + 19, y0, 1), new(x + pitch / 2 + 19, y0 + RowTall, 1), new(x + pitch / 2 - 19, y0 + RowTall, 1)], DialPlate.Gloss, shadow: true);
                d.Text(value.ToString("X2", CultureInfo.InvariantCulture), x + pitch / 2, y + 1, on ? t.Ink : edited ? DialShapes.GoodInk : value == 0 ? here ? t.Label : zero : t.Value, 24, SKTextAlign.Center, on ? SaveDial.Under : value == 0 ? null : t.Shade);
                var plain = value is >= 0x20 and < 0x7F;
                d.Text(plain ? ((char)value).ToString() : ".", right - 61 + column * 7 + p.E(y), y + 1, on ? t.Rim : edited ? DialShapes.GoodInk : plain ? TouchArt.Soft : here ? t.Label : zero, align: SKTextAlign.Center);
            }
        }
    }

    /// <summary>What the byte is worth, read every way, and the sixteen keys that write it.</summary>
    private void Keys(TouchArt a, float left)
    {
        var p = a.P;
        var keysTall = MathF.Min(64, (p.Height - 48 - 126 - 6) / 4);
        var keysTop = p.Height - 48 - 6 - keysTall * 4;
        var facts = MathF.Min(22, (keysTop - 48) / 5);
        var (value, half) = (ByteAt(_offset), _half == _offset);
        a.Layer("byte", (_offset, _stamp, half, _edits.Count), b =>
        {
            var (t, d) = (DialTone.Current, b.A);
            var shape = TouchPage.Band(y => left + p.E(y), _ => p.Width + 4, -4, p.Height + 4, 0);
            d.Plate(shape, new(t.Panel, t.Panel, t.Edge, 1));
            b.NamePlate($"Byte 0x{_offset:X}", left + 12, p.Width - 78 - left - p.E(6));
            var y = 48 + facts * 1.8f;
            var x = left + p.E(y) + 14;
            var text = value.ToString("X2", CultureInfo.InvariantCulture);
            d.Text(text, x, y, t.Rim, 48, shade: t.Shade);
            // Under the digit the next key writes.
            var one = ChipArt.Measure(text[..1], 48);
            if (half) d.Rect(x + one + 1, y + 27, x + ChipArt.Measure(text, 48), y + 30, t.Edge);
            else d.Rect(x, y + 27, x + one - 1, y + 30, t.Edge);

            int At(int offset) => ByteAt(offset);
            string Wide(int bytes)
            {
                if (_offset + bytes > _bytes.Length) return "-";
                uint whole = 0;
                for (var i = 0; i < bytes; i++) whole |= (uint)At(_offset + i) << 8 * i;
                return whole.ToString(CultureInfo.InvariantCulture);
            }
            (string Name, string Value)[] all = [("Decimal", value.ToString(CultureInfo.InvariantCulture)), ("Signed", ((sbyte)value).ToString(CultureInfo.InvariantCulture)),
                ("16-bit", Wide(2)), ("32-bit", Wide(4)), ("Bits", $"{Convert.ToString(value >> 4, 2).PadLeft(4, '0')} {Convert.ToString(value & 15, 2).PadLeft(4, '0')}")];
            for (var i = 0; i < all.Length; i++)
            {
                var at = 48 + facts * (i + 0.5f);
                d.Text(all[i].Name, left + p.E(y) + 82, at, TouchArt.Soft);
                d.Text(all[i].Value, p.Width - 7, at, t.Rim, align: SKTextAlign.Right, shade: t.Shade);
            }
        }, new(left + p.E(p.Height) - 4, 0, p.Width + 1, p.Height + 1));

        if (_edits.Count > 0)
            a.Button(DialArt.Lean(p.Width - 72, p.Width - 5, 3, 45, 0, 2), $"{_edits.Count} changed", null, () => Once(ShowActionsAsync));
        for (var i = 0; i < 16; i++)
        {
            var digit = i;
            var (x, y) = (p.Width - 6 - (4 - i % 4) * 47 + 1, keysTop + i / 4 * keysTall);
            a.Button(DialArt.Lean(x, x + 44, y, y + keysTall - TouchPage.Gap, 0, 2), i.ToString("X", CultureInfo.InvariantCulture), null, () => Write(digit), size: 24);
        }
        a.Ends("Undo", _past.Count > 0 ? UndoOne : null, "Done", () => Once(CloseAsync), wheel: false, left: left - 2);
    }

    /// <summary>The rows follow the finger, one at a time.</summary>
    private sealed class RowsGrip(HexEditorPage page) : ITouchGrip
    {
        private float _y;
        private int _from;
        public bool Down(SKPoint at) => false;
        public bool Take(SKPoint from, SKPoint to)
        {
            if (MathF.Abs(to.X - from.X) > MathF.Abs(to.Y - from.Y)) return false;
            (_y, _from) = (from.Y, page._top);
            Move(to);
            return true;
        }
        public void Move(SKPoint to)
        {
            var top = Math.Clamp(_from + (int)MathF.Round((_y - to.Y) / RowTall), 0, page.LastTop);
            if (top == page._top) return;
            page._top = top;
            page._canvas.InvalidateSurface();
        }
        public void Let(SKPoint at, SKPoint speed, bool cut) { }
    }
}
