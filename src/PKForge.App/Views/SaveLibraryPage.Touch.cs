using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The saves for the fingers: the list at the left of a slanted cut, the save it is on at the right with what can be
/// done with it under the thumb, and the way into the Hall of Fame at the top.
/// </summary>
public sealed partial class SaveLibraryPage
{
    private Grid _padPage = null!;
    private SKCanvasView? _touch;
    private TouchBoard? _touchBoard;
    private CutList? _cut;
    private CutRows? _cutRows;
    private readonly TouchStrips<(int Row, int Part)> _strips = new();
    private readonly TouchCovers _covers = new();
    /// <summary>The cursor went somewhere else: its row comes into sight.</summary>
    private bool _reveal;
    /// <summary>This page closes: nothing on it answers any more.</summary>
    private bool _leaving;

    private static DialTone Tone => DialTone.Current;

    /// <summary>Puts on the look the player chose: the pad's page, or the fingers'.</summary>
    private void Dress()
    {
        var touch = TouchMode.On;
        _padPage.IsVisible = !touch;
        if (_touch is not null) _touch.IsVisible = touch;
        if (!touch)
        {
            DropTouch();
            Redraw();
            return;
        }
        if (_touch is null)
        {
            var canvas = _touch = new SKCanvasView { EnableTouchEvents = true };
            var frame = new FrameInvalidator(canvas);
            _touchBoard = new TouchBoard(canvas, frame.Request)
            {
                Busy = () => _leaving || _museumOpen || IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) == false,
                Swiped = way => SelectChip(_viewModel.ChipIndex + way),
            };
            _cut = new CutList(Dispatcher);
            canvas.PaintSurface += PaintGuard.Wrap("SaveLibraryPage.Touch", (_, args) => _touchBoard.Paint(args.Surface.Canvas, args.Info, PaintTouch));
            canvas.Touch += TouchGuard.Wrap("SaveLibraryPage.Touch", (_, args) => _touchBoard.Touch(args));
            _hostGrid.Insert(1, canvas);
        }
        _reveal = true;
        _touchBoard!.Redraw();
    }

    private void DropTouch()
    {
        _touchBoard?.Drop();
        _cut?.Stop();
    }

    private void RedrawTouch()
    {
        if (TouchMode.On) _touchBoard?.Redraw();
    }

    /// <summary>The first and the last row the fingers' list shows whole.</summary>
    private (int First, int Last) InSight()
    {
        if (_cutRows is not { } rows || _cut is not { } list) return (0, int.MaxValue);
        var first = (int)MathF.Ceiling(list.Offset / rows.Pitch - .01f);
        return (first, Math.Max(first, (int)((list.Offset + rows.Bottom - rows.Top) / rows.Pitch + .01f) - 1));
    }

    private void Take(int index)
    {
        if (index == _index) return;
        _index = index;
        ShowFiche(Current, atOnce: true);
        Redraw();
    }

    // ── The page ───────────────────────────────────────────────────────────

    private void PaintTouch(TouchArt a)
    {
        var p = a.P;
        a.Ground();
        // The cut leans as it does on a phone, however tall the page.
        var (from, lean) = (484 + MathF.Round((p.Width - TouchPage.Wide) * .5f), .2f * 314 / (p.Height - 46));
        float Edge(float y) => from - (y - 46) * lean;

        var rows = _viewModel.Rows;
        if (rows.Count > 0)
        {
            PaintSaves(a, Edge);
            PaintSave(a, Edge, lean, Current ?? rows[0]);
        }
        else if (_viewModel.Status.Length > 0)
        {
            var lines = TouchArt.Words(_viewModel.Status, p.Width - 160, 4, 24);
            for (var i = 0; i < lines.Count; i++) a.A.Text(lines[i], p.Width / 2, p.Height / 2 + (i - (lines.Count - 1) / 2f) * 28, Tone.Rim, 24, SKTextAlign.Center, Tone.Shade);
        }
        PaintTop(a, from);
        a.Back(() =>
        {
            if (_leaving) return;
            _leaving = true;
            _ = Navigation.PopAsync();
        });
    }

    private void PaintTop(TouchArt a, float edge)
    {
        var chips = _viewModel.Chips.ToList();
        a.Layer("top", string.Join('|', chips.Select(chip => $"{chip.Label} {chip.Count}")) + _viewModel.ChipIndex, b =>
        {
            b.A.Text("Saves", 62, 21, Tone.Rim, 24, shade: Tone.Shade);
            var x = 142f;
            for (var i = 0; i < chips.Count; i++)
            {
                var (to, name, count, on) = (i, chips[i].Label, chips[i].Count.ToString(System.Globalization.CultureInfo.InvariantCulture), i == _viewModel.ChipIndex);
                var word = ChipArt.Measure(name);
                var asks = word + 6 + ChipArt.Measure(count);
                var wide = MathF.Max(62, asks + 26);
                var shape = DialArt.Lean(x, x + wide, 1, 43, -8, 2);
                b.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
                var at = x + wide / 2 - 4 - asks / 2;
                b.A.Text(name, at, 23, on ? Tone.Ink : Tone.ColdInk, shade: on ? SaveDial.Under : Tone.Shade);
                b.A.Text(count, at + word + 6, 23, on ? Tone.Ink : TouchArt.Soft, shade: on ? SaveDial.Under : Tone.Shade);
                b.Hit(DialArt.Lean(x - 1, x + wide + 2, 0, 45, -8, 0), on ? null : () => SelectChip(to));
                x += wide + 3;
            }
            Fame(b, MathF.Max(x, edge) + 5);
        }, new(0, 0, a.P.Width + 1, 46));
    }

    // The horizon the Hall of Fame opens on, at its hour.
    private static readonly SKColor Dusk = new(0x7A, 0x3A, 0x68), DuskLow = new(0x92, 0x4A, 0x6C), DuskRim = new(0xFF, 0xD6, 0xC4), DuskShade = new(0x46, 0x22, 0x54);

    private void Fame(TouchArt b, float x)
    {
        var right = b.P.Width + 3;
        DialPoint[] shape = [new(x, 1, 2), new(right, 1), new(right, 43), new(x - 8, 43, 2)];
        b.A.Plate(shape, new DialPlate(Dusk, DuskLow, DuskRim, 1));
        var word = ChipArt.Measure("Hall of Fame", 24);
        var peak = right - 68;
        if (x + 14 + word + 20 < peak - 20)
        {
            b.A.Poly(new SKColor(0x6E, 0x62, 0x92), new(peak, 6), new(peak + 18, 42), new(peak - 18, 42));
            b.A.Poly(new SKColor(0xCC, 0xC6, 0xDA), new(peak, 6), new(peak + 12, 30), new(peak + 8, 34), new(peak + 4, 30), new(peak, 34), new(peak - 4, 30), new(peak - 8, 34), new(peak - 12, 30));
        }
        b.A.Text("Hall of Fame", x + 14, 22, SKColors.White, 24, shade: DuskShade);
        b.Hit([new(x - 1, 0), new(right, 0), new(right, 45), new(x - 10, 45)], () => MuseumAsync().Observe("saves", ReportError));
    }

    // ── The list ───────────────────────────────────────────────────────────

    private void PaintSaves(TouchArt a, Func<float, float> edge)
    {
        var (p, rows) = (a.P, _viewModel.Rows);
        var board = _cutRows = new CutRows(edge, 48, p.Height, rows.Count, 51, (row, y) => PaintSaveRow(a, edge, row, y));
        if (_reveal && _index < rows.Count) _cut!.Reveal(board, _index);
        _reveal = false;
        _strips.Begin(a);
        a.A.Canvas.Save();
        a.A.Canvas.ClipRect(new SKRect(0, 46, p.Width, p.Height + 1));
        _cut!.Paint(a, board);
        a.A.Canvas.Restore();
    }

    private void PaintSaveRow(TouchArt a, Func<float, float> edge, int row, float y)
    {
        const float tall = 48;
        var (p, save, on) = (a.P, _viewModel.Rows[row], row == _index);
        var (foot, end, inset) = (y + tall, CutList.Room, on ? 2 : 1);
        float Right(float at) => edge(at) - end;
        a.A.Plate([new(8, y, 2), new(Right(y), y, 2), new(Right(foot), foot, 2), new(8, foot, 2)],
            on ? DialPlate.Gloss : new DialPlate(PksmPaint.Mix(Tone.ColdTop, Tone.PlaceTop, .5f), PksmPaint.Mix(Tone.ColdBottom, Tone.Panel, .35f), Tone.Line, 1), shadow: on);
        a.A.Poly(Tone.Dark, new(8 + inset, y + inset), new(62, y + inset), new(62 - (tall - inset * 2) * .2f, foot - inset), new(8 + inset, foot - inset));
        // Its words are fitted where the row is at its shortest: they stay as they are while it moves.
        var room = Right(p.Height) - 78;
        var tag = ChipArt.Fit(save.Tag, room * .6f);
        var within = new SKRect(0, 47, p.Width, p.Height + 1);
        _strips.Lay(a, (row, 0), (save, on, room), new(8, 100, Right(p.Height), 100 + tall), new(0, y - 100), within, b =>
        {
            _covers.Paint(b, save.Entry.Save, 33, 100 + tall / 2, 40);
            var (name, size) = TouchArt.Sized(TitleOf(save), room);
            b.A.Text(name, 70, 115, on ? Tone.Ink : Tone.Rim, size, shade: on ? SaveDial.Under : Tone.Shade);
            b.A.Text(ChipArt.Fit(save.Who, room - (tag.Length > 0 ? ChipArt.Measure(tag) + 14 : 0)), 69, 138, on ? Tone.Light ? Tone.Ink : Tone.ColdInk : TouchArt.Soft);
        });
        if (tag.Length > 0)
        {
            var wide = ChipArt.Measure(tag) + 2;
            _strips.Lay(a, (row, 1), (tag, on), new(20, 100, 20 + wide, 100 + tall), new(Right(foot) - 8 - wide - 20, y - 100), within, b => b.A.Text(tag, 20, 138, on ? Tone.Ink : Tone.Best));
        }
        // The room between two rows is the upper one's.
        if (foot > 48) a.Hit([new(-2, MathF.Max(47, y - 1)), new(Right(MathF.Max(47, y - 1)), MathF.Max(47, y - 1)), new(Right(foot + 2), foot + 2), new(-2, foot + 2)],
            on ? null : () => Take(row), hold: at =>
            {
                Take(row);
                ShowCardAsync(save).Observe("saves", ReportError);
                return DoneGrip.One;
            });
    }

    // ── The save the cursor is on ──────────────────────────────────────────

    // Where the save's Pokémon stand, up to the page's side.
    private (float Top, float Foot) _portraits;

    private void PaintSave(TouchArt a, Func<float, float> edge, float lean, SaveLibraryRow row)
    {
        // What was read is only shown with the save it was read from.
        var insight = ReferenceEquals(_shown, row) ? _insight : null;
        var unread = ReferenceEquals(_shown, row) && _unreadable;
        a.Layer("save", (row, insight, unread), b =>
        {
            var p = b.P;
            var (right, save) = (p.Width, row.Entry.Save);
            b.A.Plate([new(edge(45), 45), new(right + 4, 45), new(right + 4, p.Height + 4), new(edge(p.Height + 4), p.Height + 4)], new DialPlate(Tone.Panel, Tone.Panel, Tone.Edge, 1));

            var born = $"Generation {save.Generation}" + (save.Language is { Length: > 0 } language ? $" · {language}" : "");
            b.A.Text(born, right - 8, 69, TouchArt.Soft, align: SKTextAlign.Right);
            var (name, size) = TouchArt.Sized(TitleOf(row), right - 8 - ChipArt.Measure(born) - 34 - edge(82) - 18);
            b.A.Plate(DialArt.Lean(edge(52) + 2, edge(52) + 34 + ChipArt.Measure(name, size), 52, 84, -32 * lean, 2), DialPlate.Gloss, shadow: true);
            b.A.Text(name, edge(82) + 18, 69, Tone.Ink, size, shade: SaveDial.Under);

            var foot = p.Height - 64;
            var facts = FactsOf(row, insight);
            var most = p.Height > 420 ? 3 : 2;
            var lines = Math.Min(most, Math.Max(2, (facts.Count + 2) / 3));
            var top = foot - 5 - lines * 20;
            var tall = (top - 6 - 92 - 3) / 2;
            var note = insight is not null ? null : unread ? "This file couldn't be read for more." : "Reading the save…";
            _portraits = (92, 92 + 2 * tall + 3);
            for (var i = 0; i < 6; i++) Portrait(b, edge, lean, i, 92 + i / 3 * (tall + 3), tall, insight?.PartyMembers is { } party && i < party.Count ? MemberOf(party[i]) : null, insight is not null);
            if (note is not null)
            {
                var y = 92 + tall + 1.5f;
                b.A.Text(note, (edge(y) + 12 + right) / 2, y, Tone.Rim, align: SKTextAlign.Center, shade: Tone.Shade);
            }
            for (var i = 0; i < Math.Min(facts.Count, lines * 3); i++)
            {
                var y = top + i / 3 * 20;
                var x = edge(y + 18) + 10;
                var wide = (right - 6 - x) / 3;
                x += i % 3 * wide;
                // The last one takes what is left of its line: a date is long.
                if (i >= 6 && i == facts.Count - 1) wide = right - 6 - x;
                b.A.Rect(x, y, x + wide - 4, y + 18, i / 3 % 2 == 0 ? PksmPaint.Mix(Tone.Dark, Tone.ColdTop, .55f) : Tone.Dark);
                b.A.Text(facts[i].Label, x + 6, y + 9, TouchArt.Soft);
                b.A.Text(ChipArt.Fit(facts[i].Value, wide - 20 - ChipArt.Measure(facts[i].Label)), x + wide - 10, y + 9, Tone.Rim, align: SKTextAlign.Right);
            }

            // Under the right thumb.
            float Side(float y) => edge(foot) + 12 - (y - foot) * .2f;
            var (bottom, start) = (p.Height - 10, Side(foot));
            var grow = (right - TouchPage.Wide) * .2f;
            var (card, snapshot) = (90 + grow, 106 + grow);
            b.Button(DialArt.Lean(start, start + card, foot, bottom, -11, 2), "Card", "card", () => ShowCardAsync(row).Observe("saves", ReportError), stacked: true);
            b.Button(DialArt.Lean(start + card + 4, start + card + 4 + snapshot, foot, bottom, -11, 2), "Snapshot", "px_preset", () => SnapshotAsync(row).Observe("saves", ReportError), stacked: true);
            start += card + snapshot + 8;
            b.Button([new(start, foot, 2), new(right - 4, foot, 2), new(right - 4, bottom, 2), new(start - 11, bottom, 2)], "Open", "px_game", () => OpenAsync(save).Observe("saves", ReportError), TouchLook.Lit, 24, scale: 2);
        });
        a.Cut(_portraits.Top, _portraits.Foot);
    }

    /// <summary>Its name as Home says it.</summary>
    private static string TitleOf(SaveLibraryRow row) => new SaveCard(row.Entry.Save).ShelfTitle;

    private static List<SavesPaint.Fact> FactsOf(SaveLibraryRow row, SaveInsight? insight)
    {
        var facts = new List<SavesPaint.Fact>();
        if (insight is null) return facts;
        facts.Add(new("Trainer", insight.Trainer));
        if (insight.Badges is { Total: > 0 } badges) facts.Add(new("Badges", $"{badges.Earned} of {badges.Total}"));
        if (insight.DexTotal > 0) facts.Add(new("Pokédex", Count(insight.DexCaught)));
        facts.Add(new("ID No.", insight.Ids.TidText));
        facts.Add(new("In boxes", Count(insight.Boxed)));
        facts.Add(new("Shiny", Count(insight.Shiny)));
        if (insight.Money > 0) facts.Add(new("Money", Count(insight.Money)));
        if (row.Entry.Save.LastModified is { } modified) facts.Add(new("Changed", RestorePoints.When(modified, DateTimeOffset.Now)));
        return facts;
    }

    /// <summary>One of the team on its type's colour, cut by its leaning tile, its name on a dark band: above it in the first row, below in the second.</summary>
    private void Portrait(TouchArt b, Func<float, float> edge, float lean, int i, float top, float tall, SavesPaint.Member? member, bool read)
    {
        const float band = 15;
        var (bottom, first) = (top + tall, i < 3);
        // As wide as the second row allows, so the six stand as one block.
        var wide = (b.P.Width + 3 - (edge(top) + 12) - 6) / 3;
        float Left(float y) => edge(top) + 12 + i % 3 * (wide + 3) - (y - top) * lean;
        float Right(float y) => i % 3 == 2 ? b.P.Width + 4 : Left(y) + wide;
        DialPoint[] shape = [new(Left(top), top), new(Right(top), top), new(Right(bottom), bottom), new(Left(bottom), bottom)];
        if (member is null)
        {
            b.A.Plate(shape, DialPlate.Flat(read ? Tone.Dark : PksmPaint.Mix(Tone.Dark, Tone.Panel, .5f)));
            return;
        }
        var (night, colour) = (new SKColor(20, 20, 40), member.Type is { } type && !member.Egg ? InfoKit.TypeColor(type).ToSKColor() : new SKColor(0x4A, 0x6A, 0xA8));
        b.A.Plate(shape, new DialPlate(PksmPaint.Mix(colour, night, .15f), PksmPaint.Mix(colour, night, .35f), null, 0));
        var c = b.A.Canvas;
        var (roof, floor) = first ? (top + band, bottom) : (top, bottom - band);
        c.Save();
        using (var path = DialArt.Path(shape)) c.ClipPath(path);
        c.ClipRect(new SKRect(0, roof, b.P.Width + 1, floor));
        var stripe = PksmPaint.Mix(colour, new SKColor(10, 10, 30), .42f);
        for (var x = Left(top) - tall; x < Right(top) + tall; x += 9)
            b.A.Poly(stripe, new(x + tall * .55f, top), new(x + tall * .55f + 1, top), new(x + 1, bottom), new(x, bottom));
        var (middle, room) = ((Left(bottom) + MathF.Min(Right(top), b.P.Width)) / 2, floor - roof);
        if (member.Egg)
        {
            if (HowToGetPaint.KindIcon("Egg") is { } egg)
            {
                var side = MathF.Min(32, room - 8);
                c.DrawImage(egg, SKRect.Create(middle - side / 2, (roof + floor - side) / 2, side, side), ChipArt.Nearest);
            }
        }
        else if (_sprites.TryGetShowdownFront(member.Look, b.Board.Arrived, out var art))
        {
            art ??= _sprites.GetSprite(member.Look);
            if (art is null) _sprites.Warm(member.Look, b.Board.Arrived);
            else
            {
                var drawn = ChipArt.Bounds(art);
                // Close up: whole pixels, and a wide one still more or less in its tile.
                var step = Math.Clamp(MathF.Floor(room * 6 / Math.Max(drawn.Height, drawn.Width * .75f)), 2, MathF.Max(2, MathF.Floor(wide * 4.6f / drawn.Width)));
                var high = drawn.Height * step / 3;
                b.A.Picture(SpriteImages.Of(art), drawn, middle, high <= room ? (roof + floor) / 2 : roof + 2 + high / 2, step, standing: false);
            }
        }
        c.Restore();
        // The name's band, dark on every theme.
        var (b0, b1) = first ? (top, top + band) : (bottom - band, bottom);
        b.A.Plate([new(Left(b0), b0), new(Right(b0), b0), new(Right(b1), b1), new(Left(b1), b1)], DialPlate.Flat(new SKColor(2, 5, 14)));
        var centre = (Left(b1) + MathF.Min(Right(b0), b.P.Width)) / 2;
        b.A.Text(ChipArt.Fit(member.Name, wide - 14), centre, (b0 + b1) / 2, SKColors.White, align: SKTextAlign.Center);
        if (!member.Look.Shiny || member.Egg) return;
        var star = new SKPoint(MathF.Min(Right(roof + 10), b.P.Width) - 14, roof + 10);
        SearchListPaint.PaintStar(c, star, 6.5f, MenuPaint.Outline);
        SearchListPaint.PaintStar(c, star, 5, MenuPaint.Gold);
    }
}
