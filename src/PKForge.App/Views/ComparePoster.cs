using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// Two Pokémon as a duel's poster: one above, one below, and between them a belt with what is
/// compared. The white line along the belt climbs toward the weaker one, slice by slice; where they
/// are the same it stays in the middle, and between two exact copies there is none.
/// </summary>
internal sealed partial class ComparePoster : DialScreen<CompareAnswer>
{
    private readonly CompareTable _table;
    private MonComparison _model;
    private Sheet[] _sheets;
    private int _tab, _focus;

    /// <summary>Opens the poster over a page; what it is left with, or null when it is simply closed.</summary>
    public static async Task<CompareAnswer?> ShowAsync(Grid host, ISpriteService sprites, CompareTable table, CompareStart start)
    {
        var poster = new ComparePoster(host, sprites, table, start);
        table.Changed += poster.Read;
        poster.Open();
        if (!start.Again) poster.Weigh(true);
        try { return await poster.Completion; }
        finally { table.Changed -= poster.Read; }
    }

    private ComparePoster(Grid host, ISpriteService sprites, CompareTable table, CompareStart start) : base(host, sprites)
    {
        _table = table;
        _model = table.Compare();
        _sheets = Sheets();
        _better = [table.BetterAt(0), table.BetterAt(1)];
        _focus = Math.Clamp(start.Side, 0, 1);
        _tab = Place(start.Page);
    }

    /// <summary>Where a page is among the tabs; the one before it when these two don't have it.</summary>
    private int Place(ComparePage page) => Math.Max(0, Array.FindLastIndex(_sheets, s => s.Page <= page));

    /// <summary>One of them says more than before (its legality).</summary>
    private void Read()
    {
        if (Closed) return;
        var page = _sheets[_tab].Page;
        _model = _table.Compare();
        _sheets = Sheets();
        _better = [_table.BetterAt(0), _table.BetterAt(1)];
        _tab = Place(page);
        Redraw();
    }

    protected override IReadOnlyList<(string Key, string Text)> Keys => _acts is not null ? [("A", "Choose"), ("B", "Close")]
        : [("A", "Summary"), .. _table.ActionsFor(_focus).Count > 0 ? [("X", "Actions")] : Array.Empty<(string, string)>(),
            .. _table.TakesMore ? [("Y", "Another one")] : Array.Empty<(string, string)>(), ("LR", "Page"), ("B", "Back")];

    protected override (string Who, string More, bool Bad) Told => _acts is not null ? (Head(_focus).Name, "", false)
        : _sheets[_tab].Said is { } said ? (said, "", false)
        : _model.Copies ? ("Exact copies", "", false)
        : (Head(_focus).Name, _model.Differences switch { 0 => "", 1 => "1 difference", var n => $"{n} differences" }, false);

    private CompareHead Head(int side) => side == 0 ? _model.Left : _model.Right;

    /// <summary>The slices come in, then the line weighs each of them.</summary>
    private void Weigh(bool first = false)
    {
        if (first) { Play("in", 0.42f); Play("belt", 0.45f, 0.12f); }
        Play("line", 1.1f, first ? 0.5f : 0);
    }

    // ── Painting ───────────────────────────────────────────────────────────

    /// <summary>The belt: a piece of a wheel whose middle is far below the page.</summary>
    private readonly record struct Belt(DialWheel Wheel, float Radius, float From, float To)
    {
        private const float Thick = 86;
        public float Outer => Radius + Thick / 2;
        public float Inner => Radius - Thick / 2;

        // Its two ends keep their heights on a wider screen: a larger circle passes there.
        public static Belt Across(float width)
        {
            var cx = width * 520 / 640;
            var radius = (cx * cx + 153 * 153) / 306;
            var wheel = new DialWheel(cx, 124 + radius);
            return new(wheel, radius, wheel.Above(radius + Thick / 2 - 4, 1), wheel.Above(radius - Thick / 2, width));
        }

        /// <summary>The height of its upper edge at x.</summary>
        public float Top(float x) => Wheel.Y - MathF.Sqrt(MathF.Max(0, Outer * Outer - (x - Wheel.X) * (x - Wheel.X)));
    }

    protected override void Paint(ChipArt a)
    {
        var open = _acts is null ? 1 - DialShapes.Settle(At("act")) : DialShapes.Settle(At("act"));
        if (open < 1) PaintPoster(a);
        if (open > 0) PaintActions(a, open);
    }

    private void PaintPoster(ChipArt a)
    {
        var t = DialTone.Current;
        var (w, foot) = (a.Page.Width, 331 + a.Page.Spare);
        var belt = Belt.Across(w);

        // The two halves, each in its Pokémon's colours, and the Pokémon.
        var moving = DialShapes.Settle(At("in"));
        for (var side = 0; side < 2; side++)
        {
            var which = side;
            using var half = Half(belt, side == 0, w, foot, a.Page.Spare);
            Keep(a, "half" + side, 0, art =>
            {
                using var shape = Half(belt, which == 0, w, foot, art.Page.Spare);
                art.Inside(shape, () =>
                {
                    art.Rect(0, -art.Page.Spare, w + 1, foot, Ground(which));
                    Bands(art, which, foot);
                });
            });
            Tap(new SKPath(half), () => Choose(which));
            if (Body(side) is { } body) a.Inside(half, () => Stand(a, body, which, belt, foot, (1 - moving) * (which == 0 ? -140 : 140)));
        }

        PaintBelt(a, belt, _sheets[_tab]);
        a.Rect(0, foot, w + 1, foot + 40 + a.Page.Spare, t.Page);
        Names(a, w);
        a.Strip([.. _sheets.Select(s => s.Tab)], _tab, w / 2, (i, shape) => Tap(shape, () => Turn(i)));
    }

    private static SKColor Ground(int side)
    {
        var t = DialTone.Current;
        return side == 0 ? t.Panel : PksmPaint.Mix(t.Panel, t.ColdTop, 0.45f);
    }

    /// <summary>What is above the belt, or below it.</summary>
    private static SKPath Half(Belt belt, bool upper, float w, float foot, float spare)
    {
        var path = new SKPath();
        const int n = 48;
        var radius = upper ? belt.Outer : belt.Inner;
        var (a0, a1) = (belt.Wheel.Above(radius, -20), belt.Wheel.Above(radius, w + 20));
        for (var i = 0; i <= n; i++)
        {
            var p = belt.Wheel.At(radius, a0 + (a1 - a0) * i / n);
            if (i == 0) path.MoveTo(p); else path.LineTo(p);
        }
        path.LineTo(w + 20, upper ? -spare - 20 : foot + 4);
        path.LineTo(-20, upper ? -spare - 20 : foot + 4);
        path.Close();
        return path;
    }

    private static readonly (float, float, float, int)[] UpperBands = [(150, 46, 1.1f, 1), (208, 10, 0.9f, 1), (228, 40, 1.2f, 2), (278, 9, 0.8f, 2), (300, 60, 1, 1), (372, 9, 0.7f, 1)];
    private static readonly (float, float, float, int)[] LowerBands = [(200, 46, 1.1f, 1), (258, 10, 0.9f, 1), (278, 40, 1.2f, 2), (330, 9, 0.8f, 2), (352, 70, 1, 1), (560, 40, 0.9f, 2)];

    private void Bands(ChipArt a, int side, float foot) =>
        a.Beams(y => 40 + Dial.E(y), side == 0 ? -a.Page.Spare : 80, foot, side == 0 ? UpperBands : LowerBands, TypeInks(side), 0.6f, 0, a.Page.Width / 640);

    /// <summary>Its types' colours; an egg has none to show.</summary>
    private SKColor[] TypeInks(int side) => [.. Head(side).Types.Select(TypeInk)];

    private static SKColor TypeInk(int type) => SkiaSharp.Views.Maui.Extensions.ToSKColor(InfoKit.TypeColor(type));

    /// <summary>What stands for a side: its large picture, or the egg. Null while it loads.</summary>
    private DialBody? Body(int side) => !Head(side).IsEgg ? Front(Head(side).Look)
        : EggSprite.Get() is { } egg ? new DialBody(egg, new SKRectI(0, 0, egg.Width, egg.Height)) : null;

    /// <summary>
    /// A Pokémon in its corner, larger than the corner: it leans on the page's edges unless its face
    /// would leave what is kept free for it, and its feet are always behind the belt or the key bar.
    /// </summary>
    private void Stand(ChipArt a, DialBody body, int side, Belt belt, float foot, float slide)
    {
        var w = a.Page.Width;
        var (width, height) = (body.Drawn.Width, body.Drawn.Height);
        var face = Face(side, body);
        var step = Large(side, body);
        var u = step / 3;
        var turned = face.Turns && (side == 0) != face.LooksRight;
        var (fx, fy) = ((turned ? width - face.X : face.X) * u, face.Y * u);
        var (bw, bh) = (width * u, height * u);
        float x, y;
        if (side == 0)
        {
            x = Math.Clamp(24 + fx, 128, 214);
            y = Math.Clamp(26 + fy, 62, 92);
            y = MathF.Max(y, belt.Top(x) + 4 - (bh - fy));
        }
        else
        {
            x = w - Math.Clamp(8 + bw - fx, 112, 200);
            y = MathF.Max(Math.Clamp(176 + fy, 212, 246), foot + 9 - (bh - fy));
        }
        a.Body(body, new(x - fx + bw / 2 + slide, y - fy + bh), step, turned);
    }

    private FrontFace Face(int side, DialBody body)
    {
        var (width, height) = (body.Drawn.Width, body.Drawn.Height);
        if (Head(side).IsEgg) return new FrontFace(width / 2f, height / 2f, Turns: false);
        var face = FrontFocus.Of(Head(side).Look, width, height);
        // Its box picture stands in for the large one: the face isn't where the table has it.
        return face.X < width && face.Y < height ? face : new FrontFace(width * 0.39f, height * 0.37f);
    }

    /// <summary>How large it stands on the poster: whole pixels, about three quarters of the page.</summary>
    private float Large(int side, DialBody body)
    {
        var most = Math.Max(1, Math.Max(body.Drawn.Width, body.Drawn.Height));
        return Head(side).IsEgg ? MathF.Floor(330f / most) : body.Large ? 700f / most : Math.Clamp(MathF.Round(760f / most), 8, 13);
    }

    private void Names(ChipArt a, float w)
    {
        for (var side = 0; side < 2; side++)
        {
            var which = side;
            var look = _focus == side ? DialPlate.Gloss : DialPlate.Cold;
            var plate = side == 0 ? a.Banner(Head(0).Name, w + 11, 28, 57, look, 28, SKTextAlign.Right, 170, Head(0).Shiny)
                : a.Banner(Head(1).Name, 178, 268, 297, look, 28, SKTextAlign.Left, 170, Head(1).Shiny);
            About(a, side, side == 0 ? w : 187, side == 0 ? 60 : 300);
            Tap(plate, () => Choose(which));
        }
        if (_model.Copies) a.Banner("Exact copies", 214, 238, 264, DialPlate.Gloss, 24);
    }

    /// <summary>The dark strip under a name: level, gender, where it lives, and whether something is wrong with it.</summary>
    private void About(ChipArt a, int side, float x, float top, bool? right = null)
    {
        var t = DialTone.Current;
        var mon = Head(side);
        List<(float Width, Action<float> Paint)> parts = [];
        if (mon.Level is { } level) parts.Add((ChipArt.Measure($"Lv. {level}"), at => a.Say($"Lv. {level}", at, top + 8, t.Best)));
        if (mon.Gender is 0 or 1)
            parts.Add((10, at => SymbolArt.Draw(a.Canvas, mon.Gender == 1 ? '♀' : '♂', at + 5, top + 8, 14, mon.Gender == 1 ? Pksm.Female : Pksm.SignalBlue)));
        var where = ChipArt.Fit(mon.Where, 190);
        parts.Add((ChipArt.Measure(where), at => a.Say(where, at, top + 8, t.ColdInk)));
        if (mon.Legal == false) parts.Add((ChipArt.Measure("Illegal"), at => a.Say("Illegal", at, top + 8, DialShapes.BadInk)));
        const float gap = 8;
        var wide = parts.Sum(p => p.Width) + gap * (parts.Count - 1);
        // Read from the page's edge inwards: the level is always the one nearest the name's end.
        var inward = right ?? side == 0;
        var left = inward ? x - wide - 24 : x;
        a.Plate(DialArt.Lean(left, inward ? x + 14 : x + wide + 24, top, top + 16, 16 * DialShapes.BannerLean, 2.5f), DialShapes.Dark);
        var at = inward ? x - 9 - wide : x + 14;
        foreach (var (width, paint) in inward ? Enumerable.Reverse(parts) : parts)
        {
            paint(at);
            at += width + gap;
        }
    }

    // ── The buttons ────────────────────────────────────────────────────────

    private void Turn(int tab)
    {
        if (tab == _tab) return;
        _tab = tab;
        Weigh();
        Redraw();
    }

    /// <summary>A touch on a side: the chosen one again opens its summary.</summary>
    private void Choose(int side)
    {
        if (side == _focus) Run(SummaryAsync);
        else Focus(side);
    }

    private void Focus(int side)
    {
        if (side == _focus) return;
        _focus = side;
        Redraw();
    }

    private async Task SummaryAsync() => _focus = await _table.SummaryAsync(_focus);

    private void End(CompareWish wish) => Leave(new CompareAnswer(wish, _focus, _sheets[_tab].Page, []));

    protected override object CursorState => (_tab, _focus, _act, _wheel?.Hot);

    protected override void Press(PadButton button)
    {
        if (ByTouch) PressTouch(button);
        else if (_acts is not null) PressAction(button);
        else PressPoster(button);
    }

    private void PressPoster(PadButton button)
    {
        switch (button)
        {
            case PadButton.L: Turn((_tab + _sheets.Length - 1) % _sheets.Length); break;
            case PadButton.R: Turn((_tab + 1) % _sheets.Length); break;
            case PadButton.Up or PadButton.Left: Focus(0); break;
            case PadButton.Down or PadButton.Right: Focus(1); break;
            case PadButton.A: Run(SummaryAsync); break;
            case PadButton.X: Act(); break;
            case PadButton.Y when _table.TakesMore: End(CompareWish.Another); break;
            case PadButton.B: Leave(); break;
        }
    }
}
