using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>How the game looks on Home: the blades are the shelf's colours, and the open one wears the cover.</summary>
internal sealed partial class GameCard
{
    private const float FirstColor = 38, OpenColor = 170, ShutColor = 9;
    private const int ColorRow = 0, CoverRow = 1, LogoRow = 2, BannerRow = 3, UndoRow = 4;

    private static readonly IReadOnlyList<(string? Key, string Name)> ShelfColors = [(null, "As the console"), .. SaveIdentityPalette.Swatches.Select(swatch => ((string?)swatch.Key, swatch.Name))];
    private static readonly GameArtKind[] Pictures = [GameArtKind.Cartridge, GameArtKind.Logo, GameArtKind.Hero];

    private int _lookRow;
    // The colour shown; written once when it is left, as telling it rebuilds the whole shelf.
    private int _color, _colorFrom = -1;
    private readonly bool[] _own = new bool[3];

    /// <summary>The rim of this side's plates: where the last colour ends.</summary>
    private static float LookRim => FirstColor + OpenColor + ShutColor * (ShelfColors.Count - 1) + 6;

    private void OpenLook()
    {
        (_lookRow, _colorFrom) = (ColorRow, -1);
        _color = Math.Max(0, ShelfColors.ToList().FindIndex(color => color.Key == _save.Identity?.ColorKey));
        SeeOwn();
        Go(GameCardFace.Look);
    }

    private void SeeOwn()
    {
        for (var i = 0; i < Pictures.Length; i++) _own[i] = _model.IsOwn(_save, Pictures[i]);
    }

    /// <summary>The colour is told when its row, its side or the card is left.</summary>
    private void LeaveLook()
    {
        if (Face != GameCardFace.Look) return;
        var key = ShelfColors[_color].Key;
        if (key == _save.Identity?.ColorKey) return;
        _model.Tell(_save, said => said with { ColorKey = key });
        Follow();
    }

    private SKColor ColorAt(int index) => SaveColors.For(ShelfColors[index].Key, _save.Generation).ToSKColor();

    // ── Painting ───────────────────────────────────────────────────────────

    private void PaintLook(ChipArt a, float spread, float rise)
    {
        if (spread < 1 || Playing("blade")) DrawColors(a, spread, DialShapes.Settle(At("blade")));
        else Keep(a, "colors", (_news, _color), art => DrawColors(art, 1, 1), new SKRect(0, -a.Page.Spare, LookRim + 1, Foot(a)));
        if (rise >= 1) Keep(a, "looks", (_news, _lookRow, _color), art => DrawLookPlates(art), new SKRect(LookRim - 110, -a.Page.Spare, a.Page.Width + 1, Foot(a)));
        else Slid(a, 420 * Squared(1 - rise), () => DrawLookPlates(a));
    }

    private void DrawColors(ChipArt a, float spread, float turned)
    {
        var count = ShelfColors.Count;
        a.Inside(Dial.Arc(-60, DialShapes.Between(Window, FirstColor, spread) + 1, Roof(a), Foot(a) + 1), () => PaintPicture(a, _save, Window));
        Shut(a, -60, DialShapes.Between(Window, FirstColor, spread), .5f * spread);
        if (_colorFrom < 0) turned = 1;
        var edges = new float[count + 1];
        edges[0] = FirstColor;
        for (var i = 0; i < count; i++) edges[i + 1] = edges[i] + DialShapes.Between(ShutColor, OpenColor, i == _color ? turned : i == _colorFrom ? 1 - turned : 0);
        for (var i = 0; i <= count; i++) edges[i] = DialShapes.Between(Window, edges[i], spread);
        for (var i = 0; i < count; i++)
        {
            if (i == _color || i == _colorFrom && turned < 1) continue;
            var (index, c) = (i, ColorAt(i));
            var shape = Dial.Arc(edges[i], edges[i + 1] + 1, Roof(a), Foot(a) + 1);
            a.Plate(shape, new DialPlate(Mix(c, SKColors.White, .12f), Mix(c, new SKColor(6, 20, 50), .22f), null, 0));
            RimLine(a, edges[i] + .5f, Mix(c, SKColors.White, .42f), 1);
            RimLine(a, edges[i + 1] - .5f, Mix(c, new SKColor(6, 20, 50), .62f), 1);
            Tap(shape, () => TakeColor(index));
        }
        // While a colour takes another's place, the cover stays before both.
        var past = turned < 1 ? _colorFrom : _color;
        if (past != _color) Plastic(past);
        Plastic(_color);
        Rims(a, edges[_color], edges[_color + 1]);
        float Middle(int i) => (edges[i] + edges[i + 1]) / 2;
        a.Inside(Dial.Arc(edges[Math.Min(past, _color)], edges[Math.Max(past, _color) + 1], Roof(a), Foot(a) + 1), () =>
        {
            var y = ChipArt.Round(149 + (Foot(a) - 331) * .3f);
            var rest = FirstColor + OpenColor / 2;
            var x = ChipArt.Round((past == _color ? Middle(_color) : rest + ShutColor * DialShapes.Between(past, _color, turned)) + Dial.E(150)) - 4;
            var dark = Mix(Mix(ColorAt(past), ColorAt(_color), turned), new SKColor(6, 20, 50), .5f);
            // The blade is the plastic itself: the cover sits in it.
            a.Plate([new(x - 69, y - 69, 1.5f), new(x + 69, y - 69, 1.5f), new(x + 69, y + 69, 1.5f), new(x - 69, y + 69, 1.5f)], new DialPlate(dark, dark, null, 0));
            CoverOf(a, _save, 132, x, y);
            Words(a, TitleOf(_save), x, y + 90, OpenColor - 18, 24, SKColors.White);
        });

        void Plastic(int i)
        {
            var (from, to, on) = (edges[i], edges[i + 1], ColorAt(i));
            a.Inside(Dial.Arc(from, to, Roof(a), Foot(a) + 1), () =>
            {
                a.Rect(from - 80, Roof(a), to + 1, Foot(a) + 1, Mix(on, new SKColor(6, 20, 50), .5f));
                a.Beams(y => from + Dial.E(y), Roof(a), Foot(a), [(4, 40, 1.6f, 1), (52, 8, 1.2f, 1), (68, 50, 1.5f, 1), (126, 9, 1.1f, 1), (142, 26, 1.4f, 1)], [on], .92f, 0, 1);
            });
        }
    }

    private (float Top, float Bottom) LookSpan(ChipArt a, int row)
    {
        var top = 46 + Up(a);
        // Four rows of a height, a shorter one under a gap.
        var h = (Foot(a) - 4 - top) / 281;
        float[] heights = [54, 60, 60, 60, 41];
        var y = top + heights[..row].Sum() * h + (row == UndoRow ? 6 : 0);
        return (y, y + heights[row] * h - 3);
    }

    private void DrawLookPlates(ChipArt a)
    {
        var k = LookRim;
        for (var i = 0; i < 5; i++) if (i != _lookRow) LookPlate(a, k, i, false);
        LookPlate(a, k, _lookRow, true);
        // The title at the top, the name of the game after it.
        var up = Up(a);
        float L(float y) => k - 10 + Dial.E(y + up);
        var x = L(23) + 24;
        var end = x + ChipArt.Measure("Look", 28) + 12;
        a.Plate([new(L(5), 5 + up, 4), new(end, 5 + up, 4), new(end + 10, 40 + up, 4), new(L(40) + 4, 40 + up, 4)], DialPlate.Gloss, shadow: true);
        a.Say("Look", x, 22.5f + up, T.Ink, size: 28, shade: Under);
        a.Say(ChipArt.Fit(TitleOf(_save), a.Page.Width - end - 28, 16), end + 18, 23 + up, Mix(T.Label, T.Value, .3f), size: 16);
    }

    private void LookPlate(ChipArt a, float k, int row, bool on)
    {
        var (top, bottom) = LookSpan(a, row);
        var (y, width) = ((top + bottom) / 2, a.Page.Width);
        var index = row;
        if (row == ColorRow)
        {
            Row(a, k, top, bottom, "Color", null, "palette", on, 28, 14);
            var name = ShelfColors[_color].Name;
            var x = k + Dial.E(y) + 40 + ChipArt.Measure("Color", 28) + 16;
            var size = DialShapes.SizeFor(name, width - 30 - x, 24);
            a.Say(name, width - 30, y, on ? T.Ink : T.Best, SKTextAlign.Right, size, on ? Under : null);
            if (on)
            {
                Arrow(a, width - 20, y, T.Ink);
                Arrow(a, width - 42 - ChipArt.Measure(name, size), y, T.Ink, left: true);
                Tap(new SKRect(width - 30, top, width + 1, bottom), () => MoveColor(1));
                Tap(new SKRect(width - 66 - ChipArt.Measure(name, size), top, width - 30, bottom), () => MoveColor(-1));
            }
            else Tap(Hung(a, k, top, bottom), () => PickLook(ColorRow));
            return;
        }
        if (row == UndoRow)
        {
            Row(a, k, top, bottom, "Back to how it came", null, "undo", on, 16, 14);
            Tap(Hung(a, k, top, bottom), () => ChooseLook(UndoRow));
            return;
        }
        var kind = Pictures[row - CoverRow];
        var (word, where, icon) = row switch
        {
            CoverRow => ("Cover", "on Home", "game"),
            LogoRow => ("Logo", "on the lower screen", "alpha"),
            _ => ("Banner", "on the lower screen", "scan"),
        };
        Row(a, k, top, bottom, "", null, icon, on, 16, 14);
        var left = k - (on ? 14 : 0) + Dial.E(y) + 40;
        a.Say(word, left, y - 8, on ? T.Ink : T.ColdInk, size: 20, shade: on ? Under : null);
        a.Say(where, left, y + 10, on ? T.Ink : Label);
        var none = false;
        float end;
        if (row == CoverRow)
        {
            end = width - 65;
            if (CardPictures.Cover(Game, 42, Arrived, out none) is { } cover) cover.Middle(a, width - 33, y);
        }
        else if (row == LogoRow)
        {
            end = width - 104;
            if (CardPictures.Logo(Game, 84, 40, Arrived, out none) is { } logo) logo.Middle(a, width - 12 - logo.Width / 2, y);
            else if (none) end = width - 14;
        }
        else
        {
            end = width - 140;
            var from = width - 128;
            var picture = CardPictures.Banner(Game, 128, bottom - top - 2, Arrived, out none);
            if (picture is not null) a.Inside([new(from, top + 1), new(width + 1, top + 1), new(width + 1, bottom - 1), new(from + 14, bottom - 1)], () =>
                picture.Draw(a, Math.Clamp(from + 72 - picture.Width * picture.Focus, width - picture.Width, from), top + 1));
            else if (none) end = width - 14;
            if (!none) { using var cut = new SKPath(); cut.MoveTo(from, top + 1); cut.LineTo(from + 14, bottom - 1); a.Outline(cut, T.Best, 1.2f); }
        }
        a.Say(ChipArt.Fit(_own[row - CoverRow] ? "Your picture" : none ? "None" : "The game's own", MathF.Max(40, end - left - ChipArt.Measure(word, 20) - 6)),
            end, y - 8, on ? T.Ink : T.Best, SKTextAlign.Right);
        Tap(Hung(a, k, top, bottom), () => ChooseLook(index));
    }

    private static void Arrow(ChipArt a, float x, float y, SKColor ink, bool left = false)
    {
        var s = left ? -1 : 1;
        a.Plate([new(x - 4 * s, y - 6), new(x + 4 * s, y), new(x - 4 * s, y + 6)], new DialPlate(ink, ink, null, 0));
    }

    // ── Keys ───────────────────────────────────────────────────────────────

    private IReadOnlyList<(string, string)> LookKeys() => _lookRow switch
    {
        ColorRow => [("◀▶", "Color"), ("B", "Back")],
        UndoRow => [("A", "Choose"), ("B", "Back")],
        _ => _own[_lookRow - CoverRow] ? [("A", "Choose"), ("X", "The game's own"), ("B", "Back")] : [("A", "Choose"), ("B", "Back")],
    };

    private void PressLook(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: PickLook((_lookRow + 4) % 5); break;
            case PadButton.Down: PickLook((_lookRow + 1) % 5); break;
            case PadButton.Left when _lookRow == ColorRow: MoveColor(-1); break;
            case PadButton.Right when _lookRow == ColorRow: MoveColor(1); break;
            case PadButton.A when _lookRow != ColorRow: ChooseLook(_lookRow); break;
            case PadButton.X when _lookRow is >= CoverRow and <= BannerRow && _own[_lookRow - CoverRow]: Run(() => OwnAgainAsync(Pictures[_lookRow - CoverRow])); break;
            case PadButton.B: Back(); break;
        }
    }

    private void PickLook(int row)
    {
        if (row == _lookRow) return;
        LeaveLook();
        _lookRow = row;
        Redraw();
    }

    private void MoveColor(int by) => TakeColor(((_color + by) % ShelfColors.Count + ShelfColors.Count) % ShelfColors.Count);

    private void TakeColor(int index)
    {
        if (_lookRow != ColorRow) _lookRow = ColorRow;
        if (index != _color)
        {
            (_colorFrom, _color) = (_color, index);
            Play("blade", 0.2f);
        }
        Redraw();
    }

    private void ChooseLook(int row)
    {
        PickLook(row);
        if (row == UndoRow) Run(AsItCameAsync);
        else Run(() => PickPictureAsync(Pictures[row - CoverRow]));
    }

    private async Task PickPictureAsync(GameArtKind kind)
    {
        (string Name, byte[] Png)? picked;
        try { picked = await _model.PickAsync(kind); }
        catch (InvalidDataException error)
        {
            await PadMenu.ShowAsync(Host, "Not a usable image", error.Message, "OK");
            return;
        }
        if (picked is not { } picture) return;
        if (!await GameArtPreview.ShowAsync(Host, picture.Png, kind, TitleOf(_save), picture.Name, SaveColors.For(ShelfColors[_color].Key, _save.Generation))) return;
        try { _model.Put(_save, kind, picture.Png); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("gameart", $"Could not keep an image: {error.Message}");
            await PadMenu.ShowAsync(Host, "Not saved", "Try again.", "OK");
            return;
        }
        SeeOwn();
        Follow();
    }

    private async Task OwnAgainAsync(GameArtKind kind)
    {
        var what = kind switch { GameArtKind.Cartridge => "cover", GameArtKind.Logo => "logo", _ => "banner" };
        if (!await PadMenu.ConfirmAsync(Host, $"The game's own {what}?", "Your picture is removed.", "Remove it")) return;
        _model.Restore(_save, kind);
        SeeOwn();
        Follow();
    }

    private async Task AsItCameAsync()
    {
        if (_color == 0 && !_own.Contains(true)) { Tell("It looks as it came."); return; }
        var goes = _own.Contains(true) ? _color == 0 ? "Your pictures are removed." : "Its color and your pictures are removed." : "Its color goes back to the console's.";
        if (!await PadMenu.ConfirmAsync(Host, "Back to how it came?", goes, TouchMode.On ? "Reset" : "Go back")) return;
        (_colorFrom, _color) = (_color, 0);
        _model.Tell(_save, said => said with { ColorKey = null });
        _model.Restore(_save, Pictures);
        SeeOwn();
        Follow();
        Play("blade", 0.3f);
    }
}
